using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HeadscaleGui.Auth;

public static class IdentitySetup
{
    public const int MinimumPasswordLength = 14;

    /// <summary>Identity (users, roles, lockout, TOTP) on the panel's PostgreSQL. Shared by the web app and the admin commands.</summary>
    public static IdentityBuilder AddPanelIdentity(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<PanelDbContext>(options => options.UseNpgsql(connectionString));
        services.AddSingleton<ILookupProtectorKeyRing, ProtectionKeyRing>();
        services.AddSingleton<ILookupProtector, AesGcmLookupProtector>();
        services.AddSingleton<IPersonalDataProtector, DefaultPersonalDataProtector>();
        return services.AddIdentityCore<PanelUser>(options =>
            {
                options.Password.RequiredLength = MinimumPasswordLength;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.User.RequireUniqueEmail = false;
                options.Tokens.AuthenticatorIssuer = "SmartDev Headscale";
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<PanelDbContext>()
            .AddSignInManager()
            .AddPasswordValidator<WeakPasswordValidator>()
            .AddDefaultTokenProviders();
    }

    public static void AddPanelAuthentication(this IServiceCollection services, bool demo = false)
    {
        if (demo)
        {
            services.AddAuthentication().AddCookie();
            services.AddCascadingAuthenticationState();
            services.AddAuthorizationBuilder()
                .AddPolicy(PanelPolicies.CanWrite, policy => policy.RequireAssertion(_ => true))
                .AddPolicy(PanelPolicies.CanAdminister, policy => policy.RequireAssertion(_ => true));
            services.AddScoped<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider, Microsoft.AspNetCore.Components.Server.ServerAuthenticationStateProvider>();
            services.AddScoped<WriteGuard>();
            return;
        }

        services.AddAuthentication(options =>
            {
                options.DefaultScheme = IdentityConstants.ApplicationScheme;
                options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
            })
            .AddIdentityCookies(cookies => cookies.ApplicationCookie?.Configure(cookie =>
            {
                cookie.LoginPath = "/login";
                cookie.Cookie.Name = "headscale-gui.auth";
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                cookie.ExpireTimeSpan = TimeSpan.FromHours(8);
                cookie.SlidingExpiration = false;
            }));
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(1));
        services.AddCascadingAuthenticationState();
        services.AddScoped<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider, PanelAuthenticationStateProvider>();
        services.AddScoped<WriteGuard>();
        services.AddAuthorizationBuilder()
            .AddPolicy(PanelPolicies.CanWrite, policy => policy.RequireRole(PanelRoles.Administrator, PanelRoles.Operator))
            .AddPolicy(PanelPolicies.CanAdminister, policy => policy.RequireRole(PanelRoles.Administrator))
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
    }
}

/// <summary>Rejects obvious passwords that still satisfy a length rule: a single repeated character, or the user name.</summary>
public sealed class WeakPasswordValidator : IPasswordValidator<PanelUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<PanelUser> manager, PanelUser user, string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return Task.FromResult(IdentityResult.Success);
        }
        if (password.Distinct().Count() < 6)
        {
            return Task.FromResult(IdentityResult.Failed(new IdentityError { Code = "WeakPassword", Description = "A senha é previsível demais. Use uma frase longa." }));
        }
        if (!string.IsNullOrEmpty(user.UserName) && password.Contains(user.UserName, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(IdentityResult.Failed(new IdentityError { Code = "WeakPassword", Description = "A senha não pode conter o nome de usuário." }));
        }
        return Task.FromResult(IdentityResult.Success);
    }
}
