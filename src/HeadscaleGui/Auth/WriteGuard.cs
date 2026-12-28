using System.Security.Claims;
using HeadscaleGui.Headscale;
using Microsoft.AspNetCore.Components.Authorization;

namespace HeadscaleGui.Auth;

/// <summary>
/// The one place where writes to Headscale are allowed or refused. Hiding a button is not security; every change goes through
/// <see cref="HeadscaleClient"/>, which asks this guard first, so a Viewer cannot change anything even by calling the page directly.
/// </summary>
public sealed class WriteGuard(AuthenticationStateProvider provider, IConfiguration settings)
{
    private bool AuthenticationOff => settings.GetValue("Headscale:Demo", false);

    public async Task<ClaimsPrincipal> UserAsync() => (await provider.GetAuthenticationStateAsync()).User;

    public async Task<string> ActorAsync()
    {
        var user = await UserAsync();
        return user.Identity?.IsAuthenticated == true ? user.Identity.Name ?? "?" : "(sem login)";
    }

    public async Task EnsureCanWriteAsync()
    {
        if (AuthenticationOff)
        {
            return; // demo data is read-only by itself
        }
        var user = await UserAsync();
        if (!(user.IsInRole(PanelRoles.Administrator) || user.IsInRole(PanelRoles.Operator)))
        {
            throw new HeadscaleException("Seu perfil só permite consultar. Peça a um Operador ou Administrador.");
        }
    }
}
