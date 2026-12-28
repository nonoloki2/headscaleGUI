using System.Security.Claims;
using HeadscaleGui.Headscale;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using QRCoder;

namespace HeadscaleGui.Auth;

public static class AuthEndpoints
{
    private const string TicketPurpose = "headscale-gui.totp-enroll";
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(10);
    private const string Generic = "Usuário ou senha inválidos.";

    public static void MapPanelAuth(this WebApplication app)
    {
        var auth = app.MapGroup("").AllowAnonymous();
        auth.MapGet("/login", LoginPage);
        auth.MapGet("/login/forgot", () => Html(AuthPages.Forgot()));
        auth.MapPost("/auth/login", Login);
        auth.MapGet("/login/2fa", TwoFactorPage);
        auth.MapPost("/auth/2fa", TwoFactor);
        auth.MapPost("/auth/2fa-recovery", Recovery);
        auth.MapGet("/login/enroll", EnrollPage);
        auth.MapPost("/auth/enroll", Enroll);
        // Logout needs a signed-in user, so it is not anonymous.
        app.MapPost("/auth/logout", Logout);
    }

    private static IResult Html(string html, int status = 200) =>
        Results.Content(html, "text/html; charset=utf-8", statusCode: status);

    private static void NoStore(HttpContext ctx) => ctx.Response.Headers.CacheControl = "no-store";

    private static string? Ip(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString();

    private static string SafeReturn(string? url) =>
        !string.IsNullOrEmpty(url) && url[0] == '/' && !url.StartsWith("//", StringComparison.Ordinal) && !url.StartsWith("/\\", StringComparison.Ordinal) ? url : "/";

    private static async Task<bool> Valid(HttpContext ctx, IAntiforgery antiforgery)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(ctx);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
    }

    private static IResult LoginForm(HttpContext ctx, IAntiforgery antiforgery, string? error = null, string? returnUrl = null)
    {
        NoStore(ctx);
        var tokens = antiforgery.GetAndStoreTokens(ctx);
        return Html(AuthPages.Login(tokens.RequestToken!, tokens.FormFieldName, error, SafeReturn(returnUrl)));
    }

    private static IResult LoginPage(HttpContext ctx, IAntiforgery antiforgery, string? returnUrl) =>
        ctx.User.Identity?.IsAuthenticated == true ? Results.Redirect("/") : LoginForm(ctx, antiforgery, null, returnUrl);

    private static async Task<IResult> Login(HttpContext ctx, IAntiforgery antiforgery, UserManager<PanelUser> users,
        SignInManager<PanelUser> signIn, AuditJournal audit, IDataProtectionProvider protection)
    {
        if (!await Valid(ctx, antiforgery)) return Results.BadRequest();
        var form = await ctx.Request.ReadFormAsync();
        var name = form["username"].ToString().Trim();
        var password = form["password"].ToString();
        var returnUrl = SafeReturn(form["returnUrl"]);
        var user = name.Length is > 0 and <= 256 ? await users.FindByNameAsync(name) : null;

        if (user is null || user.Disabled || user.Source != PanelUserSource.Local)
        {
            // Spend the same time as a real check so the answer does not reveal which users exist.
            users.PasswordHasher.VerifyHashedPassword(new PanelUser(), users.PasswordHasher.HashPassword(new PanelUser(), "x"), password);
            await audit.Record($"Falha de login ({Trim(name)})", null, Ip(ctx));
            return LoginForm(ctx, antiforgery, Generic, returnUrl);
        }

        if (!user.TwoFactorEnabled)
        {
            var check = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
            if (check.IsLockedOut) return Locked(ctx, antiforgery, user, audit, returnUrl);
            if (!check.Succeeded)
            {
                await audit.Record($"Falha de login ({Trim(name)})", null, Ip(ctx));
                return LoginForm(ctx, antiforgery, Generic, returnUrl);
            }
            // Password is right but there is no second factor yet: it must be set up before any session exists.
            var ticket = protection.CreateProtector(TicketPurpose).ToTimeLimitedDataProtector().Protect(user.Id.ToString(), TicketLifetime);
            return Results.Redirect("/login/enroll?ticket=" + Uri.EscapeDataString(ticket));
        }

        var result = await signIn.PasswordSignInAsync(user, password, isPersistent: false, lockoutOnFailure: true);
        if (result.IsLockedOut) return Locked(ctx, antiforgery, user, audit, returnUrl);
        if (result.RequiresTwoFactor) return Results.Redirect("/login/2fa");
        await audit.Record($"Falha de login ({Trim(name)})", null, Ip(ctx));
        return LoginForm(ctx, antiforgery, Generic, returnUrl);
    }

    private static IResult Locked(HttpContext ctx, IAntiforgery antiforgery, PanelUser user, AuditJournal audit, string returnUrl)
    {
        _ = audit.Record($"Conta bloqueada por tentativas ({Trim(user.UserName)})", null, Ip(ctx));
        return LoginForm(ctx, antiforgery, "Muitas tentativas. A conta ficou bloqueada por 15 minutos.", returnUrl);
    }

    private static string Trim(string? value) => value is { Length: > 64 } v ? v[..64] : value ?? "";

    private static async Task<IResult> TwoFactorPage(HttpContext ctx, IAntiforgery antiforgery, SignInManager<PanelUser> signIn)
    {
        if (await signIn.GetTwoFactorAuthenticationUserAsync() is null) return Results.Redirect("/login");
        NoStore(ctx);
        var tokens = antiforgery.GetAndStoreTokens(ctx);
        return Html(AuthPages.TwoFactor(tokens.RequestToken!, tokens.FormFieldName, null));
    }

    private static async Task<IResult> TwoFactor(HttpContext ctx, IAntiforgery antiforgery, SignInManager<PanelUser> signIn, AuditJournal audit) =>
        await SecondStep(ctx, antiforgery, signIn, audit, recovery: false);

    private static async Task<IResult> Recovery(HttpContext ctx, IAntiforgery antiforgery, SignInManager<PanelUser> signIn, AuditJournal audit) =>
        await SecondStep(ctx, antiforgery, signIn, audit, recovery: true);

    private static async Task<IResult> SecondStep(HttpContext ctx, IAntiforgery antiforgery, SignInManager<PanelUser> signIn, AuditJournal audit, bool recovery)
    {
        if (!await Valid(ctx, antiforgery)) return Results.BadRequest();
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user is null) return Results.Redirect("/login");
        var code = (await ctx.Request.ReadFormAsync())["code"].ToString().Trim().Replace(" ", "");
        if (!recovery) code = code.Replace("-", "");
        var result = recovery
            ? await signIn.TwoFactorRecoveryCodeSignInAsync(code)
            : await signIn.TwoFactorAuthenticatorSignInAsync(code, isPersistent: false, rememberClient: false);
        if (result.Succeeded)
        {
            await audit.Record(recovery ? "Entrada no painel com código de recuperação" : "Entrada no painel", user.UserName, Ip(ctx));
            return Results.Redirect("/");
        }
        await audit.Record(result.IsLockedOut ? "Conta bloqueada por tentativas" : "Falha no segundo fator", user.UserName, Ip(ctx));
        NoStore(ctx);
        var tokens = antiforgery.GetAndStoreTokens(ctx);
        return Html(AuthPages.TwoFactor(tokens.RequestToken!, tokens.FormFieldName,
            result.IsLockedOut ? "Muitas tentativas. A conta ficou bloqueada por 15 minutos." : "Código inválido."));
    }

    private static async Task<PanelUser?> UserOfTicket(string? ticket, UserManager<PanelUser> users, IDataProtectionProvider protection)
    {
        if (string.IsNullOrEmpty(ticket)) return null;
        try
        {
            var id = protection.CreateProtector(TicketPurpose).ToTimeLimitedDataProtector().Unprotect(ticket);
            var user = await users.FindByIdAsync(id);
            return user is { Disabled: false, TwoFactorEnabled: false } ? user : null;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private static async Task<IResult> EnrollView(HttpContext ctx, IAntiforgery antiforgery, UserManager<PanelUser> users, PanelUser user, string ticket, string? error)
    {
        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await users.ResetAuthenticatorKeyAsync(user);
            key = await users.GetAuthenticatorKeyAsync(user);
        }
        var issuer = Uri.EscapeDataString("SmartDev Headscale");
        var uri = $"otpauth://totp/{issuer}:{Uri.EscapeDataString(user.UserName ?? "")}?secret={key}&issuer={issuer}&digits=6";
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.Q);
        var svg = new SvgQRCode(data).GetGraphic(4);
        var spaced = string.Join(' ', Enumerable.Range(0, (key!.Length + 3) / 4).Select(i => key.Substring(i * 4, Math.Min(4, key.Length - i * 4))));
        NoStore(ctx);
        var tokens = antiforgery.GetAndStoreTokens(ctx);
        return Html(AuthPages.Enroll(tokens.RequestToken!, tokens.FormFieldName, ticket, spaced, svg, error));
    }

    private static async Task<IResult> EnrollPage(HttpContext ctx, IAntiforgery antiforgery, UserManager<PanelUser> users, IDataProtectionProvider protection, string? ticket)
    {
        var user = await UserOfTicket(ticket, users, protection);
        return user is null ? Results.Redirect("/login") : await EnrollView(ctx, antiforgery, users, user, ticket!, null);
    }

    private static async Task<IResult> Enroll(HttpContext ctx, IAntiforgery antiforgery, UserManager<PanelUser> users, SignInManager<PanelUser> signIn,
        IDataProtectionProvider protection, AuditJournal audit)
    {
        if (!await Valid(ctx, antiforgery)) return Results.BadRequest();
        var form = await ctx.Request.ReadFormAsync();
        var ticket = form["ticket"].ToString();
        var user = await UserOfTicket(ticket, users, protection);
        if (user is null) return Results.Redirect("/login");
        if (await users.IsLockedOutAsync(user)) return Results.Redirect("/login");
        var code = form["code"].ToString().Replace(" ", "").Replace("-", "");
        if (!await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code))
        {
            await users.AccessFailedAsync(user);
            await audit.Record("Falha ao ativar o segundo fator", user.UserName, Ip(ctx));
            return await EnrollView(ctx, antiforgery, users, user, ticket, "Código inválido. Confira a hora do aparelho e tente de novo.");
        }
        await users.ResetAccessFailedCountAsync(user);
        await users.SetTwoFactorEnabledAsync(user, true);
        // The emergency administrator already has codes: the installer put them in a separate vault.
        var keptElsewhere = await users.CountRecoveryCodesAsync(user) > 0;
        var codes = keptElsewhere ? [] : await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10) ?? [];
        await signIn.SignInAsync(user, isPersistent: false);
        await audit.Record("Segundo fator ativado; entrada no painel", user.UserName, Ip(ctx));
        NoStore(ctx);
        return Html(keptElsewhere ? AuthPages.RecoveryKeptElsewhere() : AuthPages.RecoveryCodes(codes));
    }

    private static async Task<IResult> Logout(HttpContext ctx, IAntiforgery antiforgery, SignInManager<PanelUser> signIn, AuditJournal audit)
    {
        if (!await Valid(ctx, antiforgery)) return Results.BadRequest();
        await audit.Record("Saída do painel", ctx.User.FindFirstValue(ClaimTypes.Name), Ip(ctx));
        await signIn.SignOutAsync();
        return Results.Redirect("/login");
    }
}
