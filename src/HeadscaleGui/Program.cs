using System.Net;
using HeadscaleGui.Components;
using HeadscaleGui.Headscale;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
var port = builder.Configuration.GetValue("Panel:Port", 5164);
builder.WebHost.ConfigureKestrel(options =>
{
    // The panel grants administrative access to the local browser.
    // Keep these bindings fixed to loopback while panel authentication is pending.
    if (builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren().Any())
    {
        throw new InvalidOperationException("Use Panel:Port para configurar a porta local do painel.");
    }

    options.ListenLocalhost(port, listen => listen.Protocols = HttpProtocols.Http1);
});
builder.Services.AddDataProtection().AddKeyManagementOptions(options =>
    options.XmlRepository = new LocalKeyRepository());
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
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
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
