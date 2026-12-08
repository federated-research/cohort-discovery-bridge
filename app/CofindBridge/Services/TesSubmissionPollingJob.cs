using System.Text.Json;
using CofindBridge.Models;
using CofindBridge.Repositories.DbContexts;
using Hangfire;
using Hutch.Rackit.TaskApi.Models;
using Microsoft.EntityFrameworkCore;

namespace CofindBridge.Services;

public interface ITesSubmissionPollingJob
{
    Task PollInFlightSubmissionsAsync(CancellationToken cancellationToken);
}

[DisableConcurrentExecution(timeoutInSeconds: 30)]
public class TesSubmissionPollingJob : ITesSubmissionPollingJob
{
    private readonly ApplicationDbContext _db;
    private readonly ITesSubmissionService _tesSubmissionService;
    private readonly ICohortDiscoveryClient _cohortDiscoveryClient;
    private readonly ILogger<TesSubmissionPollingJob> _logger;

    public TesSubmissionPollingJob(ApplicationDbContext db,ITesSubmissionService tesSubmissionService,ICohortDiscoveryClient cohortDiscoveryClient,ILogger<TesSubmissionPollingJob> logger)
    {
        _db = db;
        _tesSubmissionService = tesSubmissionService;
        _cohortDiscoveryClient = cohortDiscoveryClient;
        _logger = logger;
    }

    public async Task PollInFlightSubmissionsAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        var inFlight = await _db.JobSubmissions.Where(j => j.Status == JobSubmissionStatus.Submitted || j.Status == JobSubmissionStatus.Polling).ToListAsync(cancellationToken);

        foreach (var submission in inFlight)
        {
            if (now >= submission.ExpiresAt)
            {
                _logger.LogWarning("TES submission {TesSubmissionId} for {JobType} job {JobUuid} expired " +
                    "(submitted {SubmittedAt:O}); no longer polling.",submission.TesSubmissionId, submission.JobType, submission.JobUuid, submission.SubmittedAt);

                submission.Status = JobSubmissionStatus.Expired;
                await _db.SaveChangesAsync(cancellationToken);
                continue;
            }

            try
            {
                await PollOneAsync(submission, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,"Error polling TES submission {TesSubmissionId} for {JobType} job {JobUuid}",
                    submission.TesSubmissionId,submission.JobType,submission.JobUuid);
            }
        }
    }

    private async Task PollOneAsync(JobSubmission submission, CancellationToken cancellationToken)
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

        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task CompleteSubmissionAsync(JobSubmission submission,TesSubmissionStatusResult status,CancellationToken cancellationToken)
    {
        _logger.LogInformation("Downloading results for TES submission {TesSubmissionId} from bucket {Bucket}",submission.TesSubmissionId,status.OutputBucket);

        using var output = await _tesSubmissionService.DownloadResultsFromS3Async(submission.TesSubmissionId.ToString(),status.OutputBucket!,cancellationToken);

        var jobResult = submission.JobType switch
        {
            JobSubmissionType.Availability => BuildAvailabilityResult(submission, output),
            JobSubmissionType.Distribution => BuildDistributionResult(submission, output),
            _ => throw new InvalidOperationException($"Unsupported job type {submission.JobType} for TES submission {submission.TesSubmissionId}.")
        };

        await _cohortDiscoveryClient.SubmitResultAsync(submission.JobUuid,submission.CollectionId,submission.QueueSuffix,jobResult,cancellationToken);

        submission.Status = JobSubmissionStatus.Completed;
        submission.CompletedAt = DateTime.UtcNow;

        _logger.LogInformation("Successfully submitted result for {JobType} job {Uuid} to collection {CollectionId}",submission.JobType,submission.JobUuid,submission.CollectionId);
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
            throw new InvalidOperationException(
                $"TES output for submission {submission.TesSubmissionId} does not contain queryResult.");
        }

        var outputResult = JsonSerializer.Deserialize<JobResult>(
                               output.RootElement.GetRawText(),
                               new JsonSerializerOptions(JsonSerializerDefaults.Web))
                           ?? throw new InvalidOperationException(
                               $"Could not deserialize distribution output for TES submission {submission.TesSubmissionId}.");

        foreach (var file in outputResult.Results.Files)
        {
            if (string.IsNullOrWhiteSpace(file.FileData))
            {
                throw new InvalidOperationException(
                    $"Distribution output for TES submission {submission.TesSubmissionId} " +
                    $"contains an empty file named '{file.FileName}'.");
            }

            file.WithData(file.FileData);
        }

        return outputResult;
    }
}
