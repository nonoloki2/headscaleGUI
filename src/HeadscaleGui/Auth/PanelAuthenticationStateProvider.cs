using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace HeadscaleGui.Auth;

/// <summary>Re-checks the signed-in user every few minutes while the page stays open: a disabled user or a changed password ends the session.</summary>
public sealed class PanelAuthenticationStateProvider(ILoggerFactory loggers, IServiceScopeFactory scopes, IOptions<IdentityOptions> options)
    : RevalidatingServerAuthenticationStateProvider(loggers)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(5);

    protected override async Task<bool> ValidateAuthenticationStateAsync(AuthenticationState authenticationState, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<PanelUser>>();
        var principal = authenticationState.User;
        if (users.GetUserAsync(principal) is not { } lookup || await lookup is not { } user || user.Disabled)
        {
            return false;
        }
        if (!users.SupportsUserSecurityStamp)
        {
            return true;
        }
        var expected = principal.FindFirstValue(options.Value.ClaimsIdentity.SecurityStampClaimType);
        return expected == await users.GetSecurityStampAsync(user);
    }
}
