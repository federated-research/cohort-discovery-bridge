using System.Text.Json;
using Hutch.Rackit.TaskApi.Models;

namespace CofindBridge.Services;

public interface ITesSubmissionService
{
    Task<string> SubmitAvailabilityTaskAsync(
        AvailabilityJob job,
        string project,
        string treName,
        CancellationToken cancellationToken);

    Task<string> SubmitDistributionTaskAsync(
        CollectionAnalysisJob job,
        string project,
        string treName,
        CancellationToken cancellationToken);

    Task<TesSubmissionStatusResult> GetSubmissionStatusAsync(
        int childSubmissionId,
        CancellationToken cancellationToken);

    Task<JsonDocument> DownloadResultsFromS3Async(
        string childSubmissionId,
        string outputBucket,
        CancellationToken cancellationToken);

    Task<int> GetChildSubmissionIdAsync(
        int parentSubmissionId,
        string treName,
        CancellationToken cancellationToken);
}

public enum TesSubmissionState
{
    Pending,
    Completed,
    Failed
}

public class TesSubmissionStatusResult
{
    public required TesSubmissionState State { get; init; }   
    public string? OutputBucket { get; init; }
    public string? ErrorMessage { get; init; }
}