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

                await PollInFlightSubmissionsAsync(collection.CollectionId, stoppingToken);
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

        // Submit the availability job to 5STES.
        var tesTaskId = await _tesSubmissionService.SubmitAvailabilityTaskAsync(
            job,
            _options.Project,
            collection.TreName,
            cancellationToken);

        _logger.LogInformation(
            "Availability job {Uuid} submitted to 5STES as submission {SubmissionId}",
            job.Uuid,
            tesTaskId);
        // Get the child submission ID
        var childSubmissionId = await _tesSubmissionService.GetChildSubmissionIdAsync(
            int.Parse(tesTaskId),
            collection.TreName,
            cancellationToken);

        // Persist the in-flight submission so a restart can resume polling it;
        // the scheduled TesSubmissionPollingJob takes it from here.
        await PersistInFlightSubmissionAsync(
            job.Uuid,
            collection.CollectionId,
            job.ProtocolVersion,
            JobSubmissionType.Availability,
            ".a",
            tesTaskId,
            childSubmissionId,
            cancellationToken);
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

        var tesTaskId = await _tesSubmissionService.SubmitDistributionTaskAsync(
            job,
            _options.Project,
            collection.TreName,
            cancellationToken);

        var childSubmissionId = await _tesSubmissionService.GetChildSubmissionIdAsync(
            int.Parse(tesTaskId),
            collection.TreName,
            cancellationToken);

        
        await PersistInFlightSubmissionAsync(
            job.Uuid,
            collection.CollectionId,
            string.Empty,
            JobSubmissionType.Distribution,
            ".b",
            tesTaskId,
            childSubmissionId,
            cancellationToken);
    }

    private async Task PersistInFlightSubmissionAsync(
        string jobUuid,
        string collectionId,
        string protocolVersion,
        JobSubmissionType jobType,
        string queueSuffix,
        string tesTaskId,
        int childSubmissionId,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            db.JobSubmissions.Add(new JobSubmission
            {
                JobUuid = jobUuid,
                CollectionId = collectionId,
                ProtocolVersion = protocolVersion,
                JobType = jobType,
                QueueSuffix = queueSuffix,
                TesTaskId = tesTaskId,
                TesSubmissionId = childSubmissionId,
                Status = JobSubmissionStatus.Submitted,
                SubmittedAt = now,
                ExpiresAt = now.AddMinutes(_tesOptions.SubmissionExpiryMinutes)
            });

            await db.SaveChangesAsync(cancellationToken);
        }

        _logger.LogInformation(
            "Persisted in-flight TES submission {ChildSubmissionId} for {JobType} job {Uuid}; " +
            "the collection's polling loop will resume checking on it.",
            childSubmissionId,
            jobType,
            jobUuid);
    }

    private async Task PollInFlightSubmissionsAsync(string collectionId, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var now = DateTime.UtcNow;

        var inFlight = await db.JobSubmissions.Where(j => j.CollectionId == collectionId)
            .Where(j => j.Status == JobSubmissionStatus.Submitted || j.Status == JobSubmissionStatus.Polling)
            .ToListAsync(cancellationToken);

        foreach (var submission in inFlight)
        {
            if (now >= submission.ExpiresAt)
            {
                _logger.LogWarning("TES submission {TesSubmissionId} for {JobType} job {JobUuid} expired " +
                    "(submitted {SubmittedAt:O}); no longer polling.",submission.TesSubmissionId, submission.JobType, submission.JobUuid, submission.SubmittedAt);

                submission.Status = JobSubmissionStatus.Expired;
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            try
            {
                await PollOneSubmissionAsync(db, submission, cancellationToken);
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
        var status = await _tesSubmissionService.GetSubmissionStatusAsync(submission.TesSubmissionId,cancellationToken);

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

        using var output = await _tesSubmissionService.DownloadResultsFromS3Async(submission.TesSubmissionId.ToString(),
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
