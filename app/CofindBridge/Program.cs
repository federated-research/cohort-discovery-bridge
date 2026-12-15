using CofindBridge.Configuration;
using CofindBridge.Data;
using CofindBridge.Endpoints;
using CofindBridge.Services;
using EasyNetQ;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddOptions<BridgeOptions>()
    .Bind(builder.Configuration.GetSection(BridgeOptions.SectionName))
    .Validate(
        options => !string.IsNullOrWhiteSpace(options.CohortDiscoveryBaseUrl),
        "CohortDiscoveryBaseUrl must be configured.")
    .Validate(
        options => !string.IsNullOrWhiteSpace(options.Project),
        "Project must be configured.")
    .ValidateOnStart();

builder.Services.Configure<TesOptions>(
    builder.Configuration.GetSection(TesOptions.SectionName));

builder.Services.Configure<CohortDiscoveryAdminOptions>(
builder.Configuration.GetSection(CohortDiscoveryAdminOptions.SectionName));

builder.Services.AddHttpClient<
    ITesSubmissionService,
    TesSubmissionService>();

builder.Services.AddHttpClient<
    ICohortDiscoveryClient,
    CohortDiscoveryClient>();

builder.Services.AddHttpClient<
    ICohortDiscoveryAdminService,
    CohortDiscoveryAdminService>();

builder.Services.Configure<S3Options>(
    builder.Configuration.GetSection(S3Options.SectionName));
builder.Services.AddSingleton<IS3Store, S3Store>();

IConfiguration configuration = builder.Configuration;
builder.Services.AddSingleton(RabbitHutch.CreateBus(
    $"host={configuration["RabbitMQ:HostAddress"]}:{int.Parse(configuration["RabbitMQ:PortNumber"]!)};" +
    $"virtualHost={configuration["RabbitMQ:VirtualHost"]};" +
    $"username={configuration["RabbitMQ:Username"]};" +
    $"password={configuration["RabbitMQ:Password"]}"));

builder.Services.AddDbContext<BridgeDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Bridge")));

builder.Services.AddScoped<ICollectionStore, CollectionStore>();

builder.Services.AddHostedService<GovernanceConfigConsumerService>();
builder.Services.AddHostedService<CohortDiscoveryPollingWorker>();

var app = builder.Build();

using (IServiceScope scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<BridgeDbContext>().Database.MigrateAsync();
}

app.MapGet("/", () => Results.Ok(new
{
    service = "Cohort Discovery Bridge",
    status = "Running"
}));

app.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy"
}));

app.MapCollectionsEndpoints();

app.Run();