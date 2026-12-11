using CofindBridge.Configuration;
using CofindBridge.Repositories.DbContexts;
using CofindBridge.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddOptions<BridgeOptions>()
    .Bind(builder.Configuration.GetSection(BridgeOptions.SectionName))
    .Validate(
        options => options.Collections.Count > 0,
        "At least one collection must be configured.")
    .Validate(
        options => options.Collections.All(c =>
            !string.IsNullOrWhiteSpace(c.CollectionId) &&
            !string.IsNullOrWhiteSpace(c.Username) &&
            !string.IsNullOrWhiteSpace(c.Password) &&
            !string.IsNullOrWhiteSpace(c.TreName)),
        "Every collection must have a collection ID, username, password and TRE name.")
    .Validate(
        options => !string.IsNullOrWhiteSpace(
            options.CohortDiscoveryBaseUrl),
        "CohortDiscoveryBaseUrl must be configured.")
    .Validate(
        options => !string.IsNullOrWhiteSpace(options.Project),
        "Project must be configured.")
    .ValidateOnStart();

builder.Services.Configure<TesOptions>(
    builder.Configuration.GetSection(TesOptions.SectionName));

builder.Services.AddHttpClient<
    ITesSubmissionService,
    TesSubmissionService>();

builder.Services.AddHttpClient<
    ICohortDiscoveryClient,
    CohortDiscoveryClient>();

builder.Services.Configure<S3Options>(
    builder.Configuration.GetSection(S3Options.SectionName));
builder.Services.AddSingleton<IS3Store, S3Store>();
builder.Services.AddHostedService<CohortDiscoveryPollingWorker>();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(connectionString));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.Migrate();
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

app.Run();