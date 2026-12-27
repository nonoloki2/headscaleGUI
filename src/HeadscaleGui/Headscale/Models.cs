using System.Text.Json.Serialization;

namespace HeadscaleGui.Headscale;

public sealed record Account(string Id, string Name, string? DisplayName = null, string? Email = null);

public sealed record Machine
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? GivenName { get; init; }
    public Account? User { get; init; }
    public bool Online { get; init; }
    public string[] IpAddresses { get; init; } = [];
    public string[] Tags { get; init; } = [];
    public string[] AvailableRoutes { get; init; } = [];
    public string[] ApprovedRoutes { get; init; } = [];
    public DateTimeOffset? LastSeen { get; init; }
    public DateTimeOffset? Expiry { get; init; }
    public string? MachineKey { get; init; }
    public string? NodeKey { get; init; }

    [JsonIgnore] public string Label => string.IsNullOrEmpty(GivenName) ? Name : GivenName;
    [JsonIgnore] public bool Expires => Expiry is { Year: > 1970 };
}

public sealed record AuthKey(string Id, Account? User, string Key, DateTimeOffset? Expiration,
    bool Reusable, bool Ephemeral, bool Used, string[]? AclTags);

public sealed record ApiKey(string Id, string Prefix, DateTimeOffset? Expiration, DateTimeOffset? LastSeen);

