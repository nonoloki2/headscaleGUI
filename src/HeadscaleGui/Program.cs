using System.Net;
using HeadscaleGui.Components;
using HeadscaleGui.Headscale;
using HeadscaleGui.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
var port = builder.Configuration.GetValue("Panel:Port", 5164);
builder.WebHost.ConfigureKestrel(options =>
{
    // The panel grants administrative access to the local browser.
    // The panel now asks for a sign-in, but it stays on loopback: reach it by SSH tunnel or a reverse proxy.
    if (builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren().Any())
    {
        throw new InvalidOperationException("Use Panel:Port para configurar a porta local do painel.");
    }

    options.ListenLocalhost(port, listen => listen.Protocols = HttpProtocols.Http1);
});
builder.Services.AddDataProtection().AddKeyManagementOptions(options =>
    options.XmlRepository = new LocalKeyRepository());
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
var demo = builder.Configuration.GetValue("Headscale:Demo", false);
if (!demo)
{
    builder.Services.AddPanelIdentity(PanelDatabase.ConnectionString(builder.Configuration));
}
builder.Services.AddPanelAuthentication(demo);
builder.Services.AddHttpClient<HeadscaleClient>(client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false
    });
builder.Services.AddSingleton<AuditJournal>();
builder.Services.AddSingleton<PanelCredential>();
builder.Services.AddScoped<PanelKeyRotation>();

if (args.Length > 0 && AdminCommands.Names.Contains(args[0]))
{
    return await AdminCommands.RunAsync(args, builder.Configuration);
}

var app = builder.Build();
app.Use(async (context, next) =>
{
    var host = context.Request.Host.Host;
    var localHost = host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));
    var origin = context.Request.Headers.Origin.ToString();
    if (!localHost || (origin.Length != 0 &&
        !origin.Equals($"http://{context.Request.Host}", StringComparison.OrdinalIgnoreCase)))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    context.Response.Headers["X-Frame-Options"] = "DENY";
    await next();
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets().AllowAnonymous();
if (!demo)
{
    app.MapPanelAuth();
    await using (var scope = app.Services.CreateAsyncScope())
    {
        var pending = await scope.ServiceProvider.GetRequiredService<PanelDbContext>().Database.GetPendingMigrationsAsync();
        if (pending.Any())
        {
            throw new InvalidOperationException("O banco do painel precisa de atualização. Execute como root: dotnet HeadscaleGui.dll migrate");
        }
    }
}
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
return 0;
