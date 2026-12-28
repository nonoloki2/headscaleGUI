using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace HeadscaleGui.Headscale;

public sealed class HeadscaleClient(HttpClient http, IConfiguration settings, PanelCredential credential, HeadscaleGui.Auth.WriteGuard guard)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public bool Demo { get; } = settings.GetValue("Headscale:Demo", false);
    public string BaseUrl { get; } = settings["Headscale:Base_Url"] ?? "http://127.0.0.1:8080";
    public bool Configured => !string.IsNullOrEmpty(credential.Value);

    public Task<Machine[]> Machines() => Demo ? Task.FromResult(DemoData.Machines) : Get<Machine[]>("node", "nodes");
    public Task<Machine> Machine(string id) => Demo
        ? Task.FromResult(DemoData.Machines.FirstOrDefault(machine => machine.Id == id)
            ?? throw new HeadscaleException("Dispositivo não encontrado."))
        : Get<Machine>($"node/{Id(id)}", "node");

    public Task<Account[]> Users() => Demo ? Task.FromResult(DemoData.Users) : Get<Account[]>("user", "users");
    public Task<AuthKey[]> AuthKeys() => Demo ? Task.FromResult(Array.Empty<AuthKey>()) : Get<AuthKey[]>("preauthkey", "preAuthKeys");
    public Task<ApiKey[]> ApiKeys() => Demo ? Task.FromResult(Array.Empty<ApiKey>()) : Get<ApiKey[]>("apikey", "apiKeys");
    public Task<string> Policy() => Demo ? Task.FromResult(DemoData.Policy) : Get<string>("policy", "policy");

    public Task CreateUser(string name, string displayName, string email) =>
        Send(HttpMethod.Post, "user", new { name, displayName, email });
    public Task RenameUser(string id, string name) => Send(HttpMethod.Post, $"user/{Id(id)}/rename/{Segment(name)}");
    public Task DeleteUser(string id) => Send(HttpMethod.Delete, $"user/{Id(id)}");
    public Task RenameMachine(string id, string name) => Send(HttpMethod.Post, $"node/{Id(id)}/rename/{Segment(name)}");
    public Task DeleteMachine(string id) => Send(HttpMethod.Delete, $"node/{Id(id)}");
    public Task SetTags(string id, string[] tags) => Send(HttpMethod.Post, $"node/{Id(id)}/tags", new { tags });
    public Task SetRoutes(string id, string[] routes) => Send(HttpMethod.Post, $"node/{Id(id)}/approve_routes", new { routes });
    public Task ExpireMachine(string id, bool disableExpiry = false, DateTimeOffset? expiry = null) =>
        Send(HttpMethod.Post, $"node/{Id(id)}/expire", expiry.HasValue ? new { expiry } : new { disableExpiry });

    public Task RegisterMachine(string user, string authId) =>
        Send(HttpMethod.Post, "auth/register", new { user, authId });

    public async Task<AuthKey> CreateAuthKey(string? user, DateTimeOffset expiration, string[] aclTags, bool reusable, bool ephemeral)
    {
        var data = await Send(HttpMethod.Post, "preauthkey", new { user, expiration, aclTags, reusable, ephemeral });
        return Read<AuthKey>(data, "preAuthKey");
    }

    public Task ExpireAuthKey(string id) => Send(HttpMethod.Post, "preauthkey/expire", new { id = Id(id) });
    public Task DeleteAuthKey(string id) => Send(HttpMethod.Delete, $"preauthkey?id={Id(id)}");

    public async Task<string> CreateApiKey(DateTimeOffset expiration)
    {
        var data = await Send(HttpMethod.Post, "apikey", new { expiration });
        return Read<string>(data, "apiKey");
    }

    public async Task VerifyApiKey(string key)
    {
        Read<Account[]>(await Send(HttpMethod.Get, "user", apiKeyOverride: key), "users");
    }

    public bool IsPanelKey(string prefix) => MatchesApiKey(credential.Value, prefix);

    internal static bool MatchesApiKey(string? apiKey, string prefix)
    {
        const string marker = "hskey-api-";
        if (prefix.StartsWith(marker, StringComparison.Ordinal) && prefix.Length >= marker.Length + 12)
            prefix = prefix.Substring(marker.Length, 12);

        return apiKey?.StartsWith(prefix + ".", StringComparison.Ordinal) == true ||
            apiKey?.StartsWith(marker + prefix + "-", StringComparison.Ordinal) == true;
    }

    public Task ExpireApiKey(string id) => Send(HttpMethod.Post, "apikey/expire", new { id = Id(id) });
    public Task DeleteApiKey(string prefix) => Send(HttpMethod.Delete, $"apikey/{Segment(prefix)}");
    public Task CheckPolicy(string policy) => Send(HttpMethod.Post, "policy/check", new { policy });
    public Task SetPolicy(string policy) => Send(HttpMethod.Put, "policy", new { policy });

    private async Task<T> Get<T>(string path, string property) => Read<T>(await Send(HttpMethod.Get, path), property);

    private static T Read<T>(JsonElement data, string property)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(property, out var value))
            throw new HeadscaleException("Resposta incompatível com a API /api/v1 do Headscale.");

        try
        {
            return value.Deserialize<T>(Json) ?? throw new HeadscaleException("Resposta vazia do Headscale.");
        }
        catch (JsonException)
        {
            throw new HeadscaleException("O formato da resposta do Headscale é incompatível.");
        }
    }

    private async Task<JsonElement> Send(HttpMethod method, string path, object? payload = null, string? apiKeyOverride = null)
    {
        if (Demo)
            throw new HeadscaleException("A demonstração é somente leitura.");
        if (method != HttpMethod.Get)
            await guard.EnsureCanWriteAsync();
        var apiKey = apiKeyOverride ?? credential.Value;
        if (string.IsNullOrEmpty(apiKey))
            throw new HeadscaleException("Configure a chave administrativa no backend para conectar ao Headscale.");

        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var server)
            || (server.Scheme != "https" && !(server.Scheme == "http" && server.IsLoopback))
            || !string.IsNullOrEmpty(server.UserInfo) || !string.IsNullOrEmpty(server.Query)
            || !string.IsNullOrEmpty(server.Fragment))
            throw new HeadscaleException("Use uma URL HTTPS ou HTTP em loopback para o Headscale.");

        using var request = new HttpRequestMessage(method, $"{server.AbsoluteUri.TrimEnd('/')}/api/v1/{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        if (payload is not null)
            request.Content = JsonContent.Create(payload, options: Json);

        try
        {
            using var response = await http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var reason = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "A chave administrativa foi recusada.",
                    HttpStatusCode.NotFound => "O recurso ou endpoint não está disponível.",
                    _ => "O servidor recusou a operação."
                };

                // Policy diagnostics help pinpoint schema errors without displaying credentials.
                if (path == "policy/check" && (int)response.StatusCode is >= 400 and < 500)
                {
                    var error = await response.Content.ReadFromJsonAsync<JsonElement>();
                    if (error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
                        reason = message.GetString() ?? reason;
                }

                throw new HeadscaleException($"{reason} (HTTP {(int)response.StatusCode})");
            }

            if (response.StatusCode == HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0)
                return default;

            return await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        }
        catch (HttpRequestException)
        {
            throw new HeadscaleException("Não foi possível alcançar o Headscale. Verifique o serviço e a URL.");
        }
        catch (OperationCanceledException)
        {
            throw new HeadscaleException("O Headscale excedeu o tempo limite. Atualize a página antes de tentar de novo.");
        }
        catch (JsonException)
        {
            throw new HeadscaleException("O Headscale retornou uma resposta que não é JSON válido.");
        }
    }

    private static string Id(string value) => ulong.TryParse(value, out var id) && id > 0
        ? id.ToString(System.Globalization.CultureInfo.InvariantCulture)
        : throw new HeadscaleException("Identificador inválido.");

    private static string Segment(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value is "." or ".." || value.IndexOfAny(['/', '\\', '%']) >= 0)
            throw new HeadscaleException("Nome ou identificador inválido.");
        return Uri.EscapeDataString(value);
    }
}

public sealed class HeadscaleException(string message) : Exception(message);

