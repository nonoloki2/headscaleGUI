using Microsoft.AspNetCore.Identity;

namespace HeadscaleGui.Auth;

public sealed class PanelUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>"Local" (password and TOTP stored here) or "Entra" (signed in through Microsoft Entra ID).</summary>
    public string Source { get; set; } = PanelUserSource.Local;
    public bool Disabled { get; set; }
}

public static class PanelUserSource
{
    public const string Local = "Local";
    public const string Entra = "Entra";
}

public static class PanelRoles
{
    /// <summary>Everything, including users and security settings.</summary>
    public const string Administrator = "Administrator";

    /// <summary>Changes machines, keys and policy. Cannot manage panel users.</summary>
    public const string Operator = "Operator";

    /// <summary>Read-only.</summary>
    public const string Viewer = "Viewer";

    public static readonly string[] All = [Administrator, Operator, Viewer];
}

public static class PanelPolicies
{
    public const string CanWrite = "CanWrite";
    public const string CanAdminister = "CanAdminister";
}
