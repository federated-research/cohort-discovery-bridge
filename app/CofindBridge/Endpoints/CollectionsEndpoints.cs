using CofindBridge.Services;

namespace CofindBridge.Endpoints;

public static class CollectionsEndpoints
{
    public static void MapCollectionsEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/collections");

        group.MapGet("/", async (ICollectionStore store, CancellationToken ct) => Results.Ok(await store.GetAllAsync(ct)));

        group.MapGet("/{collectionId}", async (string collectionId, ICollectionStore store, CancellationToken ct) =>
        {
            CollectionDto? collection = await store.GetAsync(collectionId, ct);
            return collection is null ? Results.NotFound() : Results.Ok(collection);
        });

        group.MapPost("/{collectionId}/enable", async (string collectionId, ICollectionStore store, CancellationToken ct) =>
        {
            bool found = await store.SetEnabledAsync(collectionId, true, ct);
            return found ? Results.NoContent() : Results.NotFound();
        });

        group.MapPost("/{collectionId}/disable", async (string collectionId, ICollectionStore store, CancellationToken ct) =>
        {
            bool found = await store.SetEnabledAsync(collectionId, false, ct);
            return found ? Results.NoContent() : Results.NotFound();
        });

        group.MapDelete("/{collectionId}", async (string collectionId, ICollectionStore store, CancellationToken ct) =>
        {
            bool found = await store.RemoveAsync(collectionId, ct);
            return found ? Results.NoContent() : Results.NotFound();
        });
    }
}
