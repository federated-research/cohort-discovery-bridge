using Hutch.Rackit.TaskApi.Models;

namespace CofindBridge.Services;

public interface ICohortDiscoveryClient
{
    Task<AvailabilityJob?> FetchPendingAvailabilityJobAsync(
        string collectionId,
        string taskApiClientId,
        string taskApiClientSecret,
        CancellationToken cancellationToken);

    Task<CollectionAnalysisJob?> FetchPendingDistributionJobAsync(
        string collectionId,
        string taskApiClientId,
        string taskApiClientSecret,
        CancellationToken cancellationToken);

    Task SubmitResultAsync(
        string jobId,
        string collectionId,
        string taskApiClientId,
        string taskApiClientSecret,
        JobResult result,
        CancellationToken cancellationToken);
}
