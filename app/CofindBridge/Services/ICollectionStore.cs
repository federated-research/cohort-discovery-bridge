using CofindBridge.Data;
using Microsoft.EntityFrameworkCore;

namespace CofindBridge.Services;

public sealed record CollectionDto(
    string CollectionId,
    string TreName,
    int ConsortiumId,
    bool Enabled,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed record PollingTarget(string CollectionId, string TreName, string TaskApiClientId, string TaskApiClientSecret);

public interface ICollectionStore
{
    Task<IReadOnlyList<CollectionDto>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<CollectionDto?> GetAsync(string collectionId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PollingTarget>> GetEnabledCollectionsAsync(CancellationToken cancellationToken = default);
    Task UpsertFromGovernanceAsync(string collectionId, string treName, int consortiumId, string taskApiClientId, string taskApiClientSecret, CancellationToken cancellationToken = default);
    Task DisableStaleAsync(int consortiumId, IReadOnlyCollection<string> activeTreNames, CancellationToken cancellationToken = default);
    Task<bool> SetEnabledAsync(string collectionId, bool enabled, CancellationToken cancellationToken = default);
    Task<bool> RemoveAsync(string collectionId, CancellationToken cancellationToken = default);
}

public sealed class CollectionStore : ICollectionStore
{
    private readonly BridgeDbContext _dbContext;

    public CollectionStore(BridgeDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<CollectionDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.Collections.OrderBy(c => c.TreName).Select(c => ToDto(c)).ToListAsync(cancellationToken);
    }

    public async Task<CollectionDto?> GetAsync(string collectionId, CancellationToken cancellationToken = default)
    {
        Collection? collection = await _dbContext.Collections.FindAsync([collectionId], cancellationToken);
        return collection == null ? null : ToDto(collection);
    }

    public async Task<IReadOnlyList<PollingTarget>> GetEnabledCollectionsAsync(CancellationToken cancellationToken = default)
    {
        List<Collection> collections = await _dbContext.Collections
            .Where(c => c.Enabled && c.TaskApiClientId != null && c.TaskApiClientSecret != null)
            .ToListAsync(cancellationToken);
        return collections.Select(c => new PollingTarget(c.CollectionId, c.TreName, c.TaskApiClientId!, c.TaskApiClientSecret!)).ToList();
    }

    /// <summary>Creates a collection row if one doesn't exist yet or updates its TRE name/consortium/credentials if it does.</summary>
    public async Task UpsertFromGovernanceAsync(string collectionId, string treName, int consortiumId, string taskApiClientId, string taskApiClientSecret, CancellationToken cancellationToken = default)
    {
        Collection? collection = await _dbContext.Collections.FindAsync([collectionId], cancellationToken);
        DateTime now = DateTime.UtcNow;

        if (collection == null)
        {
            _dbContext.Collections.Add(new Collection
            {
                CollectionId = collectionId,
                TreName = treName,
                ConsortiumId = consortiumId,
                TaskApiClientId = taskApiClientId,
                TaskApiClientSecret = taskApiClientSecret,
                Enabled = false,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else
        {
            collection.TreName = treName;
            collection.ConsortiumId = consortiumId;
            collection.TaskApiClientId = taskApiClientId;
            collection.TaskApiClientSecret = taskApiClientSecret;
            collection.UpdatedAt = now;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Disables any enabled collection for this consortium whose TRE is not in activeTreNames - i.e. it's no longer assigned to a 5S-TES product in the latest message.</summary>
    public async Task DisableStaleAsync(int consortiumId, IReadOnlyCollection<string> activeTreNames, CancellationToken cancellationToken = default)
    {
        List<Collection> stale = await _dbContext.Collections.Where(c => c.ConsortiumId == consortiumId && c.Enabled && !activeTreNames.Contains(c.TreName))
            .ToListAsync(cancellationToken);

        if (stale.Count == 0) return;

        DateTime now = DateTime.UtcNow;
        foreach (Collection collection in stale)
        {
            collection.Enabled = false;
            collection.UpdatedAt = now;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> SetEnabledAsync(string collectionId, bool enabled, CancellationToken cancellationToken = default)
    {
        Collection? collection = await _dbContext.Collections.FindAsync([collectionId], cancellationToken);
        if (collection == null) return false;

        collection.Enabled = enabled;
        collection.UpdatedAt = DateTime.UtcNow;

        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> RemoveAsync(string collectionId, CancellationToken cancellationToken = default)
    {
        Collection? collection = await _dbContext.Collections.FindAsync(new object?[] { collectionId }, cancellationToken);
        if (collection == null) return false;

        _dbContext.Collections.Remove(collection);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static CollectionDto ToDto(Collection c)
    {
        return new(c.CollectionId, c.TreName, c.ConsortiumId, c.Enabled, c.CreatedAt, c.UpdatedAt);
    }
}
