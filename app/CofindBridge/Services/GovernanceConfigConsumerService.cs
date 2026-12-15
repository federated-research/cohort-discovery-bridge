using CofindBridge.Models;
using EasyNetQ;
using EasyNetQ.Topology;
using System.Text;
using System.Text.Json;

namespace CofindBridge.Services;

/// <summary>
/// Consumes the same dg-export-exchange Director Governance Config messages consumed by 5S-TES and 
/// uses them to register, update or disable Cohort Discovery collections.
/// </summary>
public sealed class GovernanceConfigConsumerService : BackgroundService
{
    private const string ExchangeName = "dg-export-exchange";
    private const string QueueName = "cofind-bridge-dg-export-queue";
    private const string RoutingKey = "dg-export-routing";

    private readonly IBus _bus;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<GovernanceConfigConsumerService> _logger;

    public GovernanceConfigConsumerService(IBus bus,IServiceScopeFactory serviceScopeFactory, ILogger<GovernanceConfigConsumerService> logger)
    {
        _bus = bus;
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            Exchange exchange = await _bus.Advanced.ExchangeDeclareAsync(ExchangeName, x => x.WithType(ExchangeType.Direct), stoppingToken);

            EasyNetQ.Topology.Queue queue = await _bus.Advanced.QueueDeclareAsync(QueueName, x => x.WithArgument("x-queue-type", "classic"), stoppingToken);

            await _bus.Advanced.BindAsync(exchange, queue, RoutingKey, stoppingToken);

            _bus.Advanced.Consume(queue, (body, properties, info) => Process(body));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to subscribe to {Queue}", QueueName);
        }
    }

    private void Process(ReadOnlyMemory<byte> body)
    {
        string bodyStr = Encoding.UTF8.GetString(body.Span);

        try
        {
            DirectorGovernanceConfig? config = System.Text.Json.JsonSerializer.Deserialize<DirectorGovernanceConfig>(
                bodyStr, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (config == null)
            {
                _logger.LogError("Could not parse Director Governance message. Body: {Body}", bodyStr);
                return;
            }

            using IServiceScope scope = _serviceScopeFactory.CreateScope();
            ICohortDiscoveryAdminService adminService = scope.ServiceProvider.GetRequiredService<ICohortDiscoveryAdminService>();
            ICollectionStore collectionStore = scope.ServiceProvider.GetRequiredService<ICollectionStore>();

            ApplyConfigAsync(config, adminService, collectionStore).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process Director Governance message. Body: {Body}", bodyStr);
        }
    }

    private async Task ApplyConfigAsync(DirectorGovernanceConfig config,ICohortDiscoveryAdminService adminService,ICollectionStore collectionStore)
    {
        List<GovernanceProduct> fiveSafesTesProducts = config.EnabledProducts
            .Where(x => x.ProductMetadata?.Name?.StartsWith("5SAFETES", StringComparison.OrdinalIgnoreCase) == true).ToList();

        if (fiveSafesTesProducts.Count == 0)
        {
            _logger.LogInformation("5S-TES is not an enabled product for consortium {ConsortiumId}. No collections registered.", config.ConsortiumId);
            return;
        }

        List<int> treIds = fiveSafesTesProducts.SelectMany(x => x.AssignedTres).Distinct().ToList();
        List<string> activeTreNames = new();

        foreach (int treId in treIds)
        {
            GovernanceTre? tre = config.ConsortiumTres.FirstOrDefault(x => x.Id == treId);
            if (tre == null)
            {
                _logger.LogWarning("TRE id {TreId} is assigned to a 5S-TES product but not found in consortiumTres. Skipped.", treId);
                continue;
            }

            string treName = tre.Name.Trim();
            activeTreNames.Add(treName);

            try
            {
                CollectionRegistration registration = await adminService.EnsureCollectionAsync(treName, tre.OtherInformation, CancellationToken.None);
                await collectionStore.UpsertFromGovernanceAsync(registration.CollectionId, treName, config.ConsortiumId,  registration.TaskApiClientId,
                    registration.TaskApiClientSecret, CancellationToken.None);

                _logger.LogInformation("Registered collection {CollectionId} for TRE '{TreName}' (consortium {ConsortiumId}).", registration.CollectionId, treName, config.ConsortiumId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to ensure Cohort Discovery Collection for TRE '{TreName}' (consortium {ConsortiumId}).", treName, config.ConsortiumId);
            }
        }

        await collectionStore.DisableStaleAsync(config.ConsortiumId, activeTreNames, CancellationToken.None);
    }
}
