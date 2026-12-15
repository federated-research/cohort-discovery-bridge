using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CofindBridge.Configuration;
using Microsoft.Extensions.Options;

namespace CofindBridge.Services;

public sealed record CollectionRegistration(string CollectionId, string TaskApiClientId, string TaskApiClientSecret);

public interface ICohortDiscoveryAdminService
{
    Task<CollectionRegistration> EnsureCollectionAsync(string treName, string? aboutText, CancellationToken cancellationToken);
}

public sealed class CohortDiscoveryAdminService : ICohortDiscoveryAdminService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private const string AuthEndpoint = "api/auth/login";
    private const string CustodianEndpoint = "api/v1/custodians";
    private const string CollectionHostEndpoint = "api/v1/collection_hosts";
    private const string CollectionEndpoint = "api/v1/collections";

    private readonly HttpClient _httpClient;
    private readonly CohortDiscoveryAdminOptions _options;
    private readonly ILogger<CohortDiscoveryAdminService> _logger;
    private string? _accessToken;

    public CohortDiscoveryAdminService( HttpClient httpClient, IOptions<CohortDiscoveryAdminOptions> options, ILogger<CohortDiscoveryAdminService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        _httpClient.BaseAddress = new Uri(_options.BaseUrl.TrimEnd('/') + "/");
    }

    public async Task<CollectionRegistration> EnsureCollectionAsync(string treName, string? aboutText, CancellationToken cancellationToken)
    {
        await EnsureAuthenticationAsync(cancellationToken);

        CustodianDto custodian = await FindOrCreateCustodianAsync(treName, cancellationToken);
        CollectionHostDto host = await FindOrCreateCollectionHostAsync(custodian, cancellationToken);
        string collectionId = await FindOrCreateCollectionAsync(custodian, host, treName, aboutText, cancellationToken);

        if (string.IsNullOrWhiteSpace(host.ClientId) || string.IsNullOrWhiteSpace(host.ClientSecret))
        {
            throw new InvalidOperationException($"CollectionHost {host.Id} for TRE '{treName}' has no Task API credentials.");
        }

        return new CollectionRegistration(collectionId, host.ClientId, host.ClientSecret);
    }

    private async Task EnsureAuthenticationAsync(CancellationToken cancellationToken)
    {
        if (_accessToken != null) return;

        var payload = new { email = _options.AdminEmail, password = _options.AdminPassword };
        using StringContent content = new(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await _httpClient.PostAsync(AuthEndpoint, content, cancellationToken);
        response.EnsureSuccessStatusCode();

        Envelope<LoginData>? envelope = JsonSerializer.Deserialize<Envelope<LoginData>>(await response.Content.ReadAsStringAsync(cancellationToken), JsonOptions);

        _accessToken = envelope?.Data?.AccessToken ?? throw new InvalidOperationException("Cohort Discovery login did not return an access token.");
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
    }

    private async Task<CustodianDto> FindOrCreateCustodianAsync(string treName, CancellationToken cancellationToken)
    {
        using HttpResponseMessage listResponse = await _httpClient.GetAsync(CustodianEndpoint, cancellationToken);
        listResponse.EnsureSuccessStatusCode();

        Envelope<List<CustodianDto>>? list = JsonSerializer.Deserialize<Envelope<List<CustodianDto>>>(await listResponse.Content.ReadAsStringAsync(cancellationToken), JsonOptions);

        CustodianDto? existing = list?.Data?.FirstOrDefault(x => string.Equals(x.Name, treName, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return existing;

        _logger.LogInformation("No Custodian exists for TRE '{TreName}' - creating one.", treName);

        var creationPayload = new { name = treName };
        using StringContent content = new(JsonSerializer.Serialize(creationPayload), Encoding.UTF8, "application/json");

        using HttpResponseMessage creationResponse = await _httpClient.PostAsync(CustodianEndpoint, content, cancellationToken);
        creationResponse.EnsureSuccessStatusCode();

        Envelope<CustodianDto>? created = JsonSerializer.Deserialize<Envelope<CustodianDto>>(await creationResponse.Content.ReadAsStringAsync(cancellationToken), JsonOptions);

        // Creation responses don't include the pid field, so fetch the newly-created custodian to obtain it.
        using HttpResponseMessage getResponse = await _httpClient.GetAsync($"{CustodianEndpoint}/{created!.Data!.Id}", cancellationToken);
        getResponse.EnsureSuccessStatusCode();

        Envelope<CustodianDto>? fetched = JsonSerializer.Deserialize<Envelope<CustodianDto>>(await getResponse.Content.ReadAsStringAsync(cancellationToken), JsonOptions);
        return fetched!.Data!;
    }

    private async Task<CollectionHostDto> FindOrCreateCollectionHostAsync(CustodianDto custodian, CancellationToken cancellationToken)
    {
        using HttpResponseMessage listResponse = await _httpClient.GetAsync($"{CustodianEndpoint}/{custodian.Pid}/collection_hosts", cancellationToken);
        listResponse.EnsureSuccessStatusCode();

        Envelope<List<CollectionHostDto>>? list = JsonSerializer.Deserialize<Envelope<List<CollectionHostDto>>>(await listResponse.Content.ReadAsStringAsync(cancellationToken), JsonOptions);

        CollectionHostDto? existing = list?.Data?.FirstOrDefault();
        if (existing != null)
        {
            // The list/index endpoint never returns client_id/client_secret so fetch them directly.
            using HttpResponseMessage getResponse = await _httpClient.GetAsync($"{CollectionHostEndpoint}/{existing.Id}", cancellationToken);
            getResponse.EnsureSuccessStatusCode();

            Envelope<CollectionHostDto>? fetched = JsonSerializer.Deserialize<Envelope<CollectionHostDto>>(await getResponse.Content.ReadAsStringAsync(cancellationToken), JsonOptions);
            return fetched!.Data!;
        }

        _logger.LogInformation("No CollectionHost exists for Custodian '{CustodianName}' - creating one.", custodian.Name);

        var creationPayload = new
        {
            name = $"{custodian.Name} host",
            query_context_type = _options.QueryContextType,
            custodian_id = custodian.Id
        };

        using StringContent content = new(JsonSerializer.Serialize(creationPayload), Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await _httpClient.PostAsync(CollectionHostEndpoint, content, cancellationToken);
        response.EnsureSuccessStatusCode();

        Envelope<CollectionHostDto>? created = JsonSerializer.Deserialize<Envelope<CollectionHostDto>>(await response.Content.ReadAsStringAsync(cancellationToken), JsonOptions);
        return created!.Data!;
    }

    private async Task<string> FindOrCreateCollectionAsync(CustodianDto custodian, CollectionHostDto host, string treName, string? aboutText, CancellationToken cancellationToken)
    {
        using HttpResponseMessage listResponse = await _httpClient.GetAsync($"{CustodianEndpoint}/{custodian.Pid}/collections", cancellationToken);
        listResponse.EnsureSuccessStatusCode();

        PaginatedEnvelope<List<CollectionDto>>? list = JsonSerializer.Deserialize<PaginatedEnvelope<List<CollectionDto>>>(await listResponse.Content.ReadAsStringAsync(cancellationToken), JsonOptions);

        CollectionDto? existing = list?.Data?.Data?.FirstOrDefault(x => string.Equals(x.Name, treName, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return ExternalId(existing);

        _logger.LogInformation("No Collection exists for TRE '{TreName}' - creating one.", treName);

        var creationPayload = new
        {
            name = treName,
            description = string.IsNullOrWhiteSpace(aboutText) ? $"Dataset for {treName}" : aboutText,
            type = _options.QueryContextType,
            host_id = host.Id
        };

        string requestBody = JsonSerializer.Serialize(creationPayload);
        using StringContent content = new(requestBody, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await _httpClient.PostAsync($"{CustodianEndpoint}/{custodian.Pid}/collections", content, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogError("Collection creation failed with {StatusCode}. Request: {Request} Response: {Response}", response.StatusCode, requestBody, responseBody);
        }
        response.EnsureSuccessStatusCode();

        Envelope<CollectionDto>? created = JsonSerializer.Deserialize<Envelope<CollectionDto>>(await response.Content.ReadAsStringAsync(cancellationToken), JsonOptions);

        // Newly-created Collections default to "draft" mode - activate it.
        var transitionPayload = new { state = "active" };
        using StringContent transitionContent = new(JsonSerializer.Serialize(transitionPayload), Encoding.UTF8, "application/json");
        await _httpClient.PutAsync($"{CollectionEndpoint}/{created!.Data!.Id}/transition_to", transitionContent, cancellationToken);

        return ExternalId(created.Data!);
    }

    private static string ExternalId(CollectionDto collection)
    {
        return !string.IsNullOrWhiteSpace(collection.Pid) ? collection.Pid : collection.Id.ToString();
    }

    private sealed class Envelope<T> { public T? Data { get; set; } }
    private sealed class PaginatedEnvelope<T> { public PaginatedPage<T>? Data { get; set; } }
    private sealed class PaginatedPage<T> { public T? Data { get; set; } }
    private sealed class LoginData
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }
    }

    private sealed class CustodianDto
    {
        public int Id { get; set; }
        public string Pid { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
    }

    private sealed class CollectionHostDto
    {
        public int Id { get; set; }

        [JsonPropertyName("client_id")]
        public string? ClientId { get; set; }

        [JsonPropertyName("client_secret")]
        public string? ClientSecret { get; set; }
    }

    private sealed class CollectionDto
    {
        public int Id { get; set; }
        public string? Pid { get; set; }
        public string Name { get; set; } = string.Empty;
    }
}
