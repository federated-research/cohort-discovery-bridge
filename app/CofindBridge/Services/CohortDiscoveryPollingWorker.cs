using System.Text.Json;
using CofindBridge.Configuration;
using CofindBridge.Models;
using CofindBridge.Repositories.DbContexts;
using Hutch.Rackit.TaskApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CofindBridge.Services;

public sealed class CohortDiscoveryPollingWorker : BackgroundService
{
    private readonly ICohortDiscoveryClient _client;
    private readonly BridgeOptions _options;
    private readonly TesOptions _tesOptions;
    private readonly ILogger<CohortDiscoveryPollingWorker> _logger;
    private readonly ITesSubmissionService _tesSubmissionService;
    private readonly IServiceScopeFactory _scopeFactory;

    public CohortDiscoveryPollingWorker(
        ICohortDiscoveryClient client,
        IOptions<BridgeOptions> options,
        IOptions<TesOptions> tesOptions,
        ILogger<CohortDiscoveryPollingWorker> logger,
        ITesSubmissionService tesSubmissionService,
        IServiceScopeFactory scopeFactory)
    {
        _client = client;
        _options = options.Value;
        _tesOptions = tesOptions.Value;
        _logger = logger;
        _tesSubmissionService = tesSubmissionService;
        _scopeFactory = scopeFactory;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        if (_options.Collections.Count == 0)
        {
            throw new InvalidOperationException(
                "At least one collection must be configured.");
        }

        _logger.LogInformation(
            "Cohort Discovery Bridge started with {CollectionCount} collections",
            _options.Collections.Count);

        var pollingTasks = _options.Collections.Select(
            collection => PollCollectionAsync(collection, stoppingToken));

        await Task.WhenAll(pollingTasks);
    }

    private async Task PollCollectionAsync(
        BridgeCollectionOptions collection,
        CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Polling for Collection: {CollectionId}",
            collection.CollectionId);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var distributionJob = await _client.FetchPendingDistributionJobAsync(
                    collection.CollectionId,
                    stoppingToken);

                if (distributionJob is not null)
                {
                    await ProcessDistributionJobAsync(
                        collection,
                        distributionJob,
                        stoppingToken);
                }

                var availabilityJob = await _client.FetchPendingAvailabilityJobAsync(
                    collection.CollectionId,
                    stoppingToken);

                if (availabilityJob is not null)
                {
                    await ProcessAvailabilityJobAsync(
                        collection,
                        availabilityJob,
                        stoppingToken);
                }

                await PollInFlightSubmissionsAsync(collection, stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error polling or processing collection {CollectionId}",
                    collection.CollectionId);
            }

            try
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(
                        Math.Max(1, _options.PollIntervalSeconds)),
                    stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation(
            "Polling stopped for collection {CollectionId}",
            collection.CollectionId);
    }

    private async Task ProcessAvailabilityJobAsync(
        BridgeCollectionOptions collection,
        AvailabilityJob job,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Processing availability job {Uuid} for collection {CollectionId}",
            job.Uuid,
            collection.CollectionId);

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var submission = await PersistFetchedJobAsync(
            db,
            job.Uuid,
            collection.CollectionId,
            job.ProtocolVersion,
            JobSubmissionType.Availability,
            ".a",
            JsonSerializer.Serialize(job),
            cancellationToken);

        await AdvanceFetchedSubmissionAsync(collection, submission, db, cancellationToken);
    }

    private async Task ProcessDistributionJobAsync(
        BridgeCollectionOptions collection,
        CollectionAnalysisJob job,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Processing distribution job {Uuid} for collection {CollectionId}",
            job.Uuid,
            collection.CollectionId);

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var submission = await PersistFetchedJobAsync(
            db,
            job.Uuid,
            collection.CollectionId,
            string.Empty,
            JobSubmissionType.Distribution,
            ".b",
            JsonSerializer.Serialize(job),
            cancellationToken);

        await AdvanceFetchedSubmissionAsync(collection, submission, db, cancellationToken);
    }

    private async Task<JobSubmission> PersistFetchedJobAsync(
        ApplicationDbContext db,
        string jobUuid,
        string collectionId,
        string protocolVersion,
        JobSubmissionType jobType,
        string queueSuffix,
        string jobPayload,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        var submission = new JobSubmission
        {
            JobUuid = jobUuid,
            CollectionId = collectionId,
            ProtocolVersion = protocolVersion,
            JobType = jobType,
            QueueSuffix = queueSuffix,
            JobPayload = jobPayload,
            Status = JobSubmissionStatus.Fetched,
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(_tesOptions.SubmissionExpiryMinutes)
        };

        db.JobSubmissions.Add(submission);
        await db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Persisted job {Uuid} fetched from CDT for collection {CollectionId}; " +
            "will resume TES submission from here if the Bridge restarts before it completes.",jobUuid, collectionId);

        return submission;
    }

    private async Task AdvanceFetchedSubmissionAsync(BridgeCollectionOptions collection,JobSubmission submission,ApplicationDbContext db,CancellationToken cancellationToken)
    {
        var tesTaskId = submission.TesTaskId;
        if (tesTaskId is null)
        {
            tesTaskId = submission.JobType switch
            {
                JobSubmissionType.Availability => await _tesSubmissionService.SubmitAvailabilityTaskAsync(
                    JsonSerializer.Deserialize<AvailabilityJob>(submission.JobPayload!)!,_options.Project,
                    collection.TreName, cancellationToken),
                JobSubmissionType.Distribution => await _tesSubmissionService.SubmitDistributionTaskAsync(
                    JsonSerializer.Deserialize<CollectionAnalysisJob>(submission.JobPayload!)!,
                    _options.Project, collection.TreName, cancellationToken),
                _ => throw new InvalidOperationException($"Unsupported job type {submission.JobType} for job {submission.JobUuid}.")
            };

            _logger.LogInformation("Job {Uuid} submitted to 5STES as submission {TesTaskId}", submission.JobUuid,tesTaskId);

            submission.TesTaskId = tesTaskId;
            submission.Status = JobSubmissionStatus.TesTaskSubmitted;
            await db.SaveChangesAsync(cancellationToken);
        }

        var childSubmissionId = await _tesSubmissionService.GetChildSubmissionIdAsync(int.Parse(tesTaskId),
            collection.TreName, cancellationToken);

        submission.TesSubmissionId = childSubmissionId;
        submission.Status = JobSubmissionStatus.Submitted;
        await db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Persisted in-flight TES submission {ChildSubmissionId} for {JobType} job {Uuid}; " +
            "the collection's polling loop will resume checking on it.",
            childSubmissionId,
            submission.JobType,
            submission.JobUuid);
    }

    private async Task PollInFlightSubmissionsAsync(BridgeCollectionOptions collection, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var now = DateTime.UtcNow;

        var inFlight = await db.JobSubmissions.Where(j => j.CollectionId == collection.CollectionId)
            .Where(j => j.Status == JobSubmissionStatus.Fetched
                     || j.Status == JobSubmissionStatus.TesTaskSubmitted
                     || j.Status == JobSubmissionStatus.Submitted
                     || j.Status == JobSubmissionStatus.Polling)
            .ToListAsync(cancellationToken);

        foreach (var submission in inFlight)
        {
            if (now >= submission.ExpiresAt)
            {
                _logger.LogWarning("TES submission {TesSubmissionId} for {JobType} job {JobUuid} expired " +
                    "(created {CreatedAt:O}); no longer polling.",submission.TesSubmissionId, submission.JobType, submission.JobUuid, submission.CreatedAt);

                submission.Status = JobSubmissionStatus.Expired;
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            try
            {
                switch (submission.Status)
                {
                    case JobSubmissionStatus.Fetched:
                    case JobSubmissionStatus.TesTaskSubmitted:
                        await AdvanceFetchedSubmissionAsync(collection, submission, db, cancellationToken);
                        break;

                    default:
                        await PollOneSubmissionAsync(db, submission, cancellationToken);
                        break;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,"Error polling TES submission {TesSubmissionId} for {JobType} job {JobUuid}",
                    submission.TesSubmissionId, submission.JobType, submission.JobUuid);
            }
        }
    }

    private async Task PollOneSubmissionAsync(ApplicationDbContext db,JobSubmission submission,CancellationToken cancellationToken)
    {
        var tesSubmissionId = submission.TesSubmissionId!.Value;
        var status = await _tesSubmissionService.GetSubmissionStatusAsync(tesSubmissionId,cancellationToken);

        submission.LastPolledAt = DateTime.UtcNow;

        switch (status.State)
        {
            case TesSubmissionState.Completed:
                await CompleteSubmissionAsync(submission, status, cancellationToken);
                break;

            case TesSubmissionState.Failed:
                submission.Status = JobSubmissionStatus.Failed;
                submission.ErrorMessage = status.ErrorMessage;
                break;

            case TesSubmissionState.Pending:
                submission.Status = JobSubmissionStatus.Polling;
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task CompleteSubmissionAsync(JobSubmission submission, TesSubmissionStatusResult status, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Downloading results for TES submission {TesSubmissionId} from bucket {Bucket}",
            submission.TesSubmissionId, status.OutputBucket);

        using var output = await _tesSubmissionService.DownloadResultsFromS3Async(submission.TesSubmissionId!.Value.ToString(),
            status.OutputBucket!,cancellationToken);

        var jobResult = submission.JobType switch
        {
            JobSubmissionType.Availability => BuildAvailabilityResult(submission, output),
            JobSubmissionType.Distribution => BuildDistributionResult(submission, output),
            _ => throw new InvalidOperationException(
                $"Unsupported job type {submission.JobType} for TES submission {submission.TesSubmissionId}.")
        };

        await _client.SubmitResultAsync(submission.JobUuid,submission.CollectionId,submission.QueueSuffix,
            jobResult,cancellationToken);

        submission.Status = JobSubmissionStatus.Completed;
        submission.CompletedAt = DateTime.UtcNow;

        _logger.LogInformation("Successfully submitted result for {JobType} job {Uuid} to collection {CollectionId}",
            submission.JobType, submission.JobUuid, submission.CollectionId);
    }

    private static JobResult BuildAvailabilityResult(JobSubmission submission, JsonDocument output)
    {
        if (!output.RootElement.TryGetProperty("queryResult", out var queryResultElement))
        {
            throw new InvalidOperationException($"TES output for submission {submission.TesSubmissionId} does not contain queryResult.");
        }

        var queryResult = JsonSerializer.Deserialize<QueryResult>(queryResultElement.GetRawText(),new JsonSerializerOptions(JsonSerializerDefaults.Web))
                          ?? throw new InvalidOperationException($"Could not deserialize queryResult for TES submission {submission.TesSubmissionId}.");

        return new JobResult
        {
            Status = "ok",
            ProtocolVersion = submission.ProtocolVersion,
            CollectionId = submission.CollectionId,
            Uuid = submission.JobUuid,
            Results = queryResult
        };
    }

    private static JobResult BuildDistributionResult(JobSubmission submission, JsonDocument output)
    {
        if (!output.RootElement.TryGetProperty("queryResult", out _))
        {
            throw new InvalidOperationException($"TES output for submission {submission.TesSubmissionId} does not contain queryResult.");
        }

        var outputResult = JsonSerializer.Deserialize<JobResult>(output.RootElement.GetRawText(),new JsonSerializerOptions(JsonSerializerDefaults.Web))
                           ?? throw new InvalidOperationException($"Could not deserialize distribution output for TES submission {submission.TesSubmissionId}.");

        foreach (var file in outputResult.Results.Files)
        {
            if (string.IsNullOrWhiteSpace(file.FileData))
            {
                throw new InvalidOperationException($"Distribution output for TES submission {submission.TesSubmissionId} " +
                    $"contains an empty file named '{file.FileName}'.");
            }

            file.WithData(file.FileData);
        }

        return outputResult;
    }
}
