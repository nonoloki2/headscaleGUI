using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HeadscaleGui.Auth;

public sealed class PanelDbContext(DbContextOptions<PanelDbContext> options, ILookupProtector? protector = null, ILookupProtectorKeyRing? keyRing = null)
    : IdentityDbContext<PanelUser, IdentityRole<Guid>, Guid>(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        if (protector is not null && keyRing is not null)
        {
            // Only the TOTP secret and the recovery codes live in this table; users stay searchable by name.
            var converter = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<string?, string?>(
                plain => protector.Protect(keyRing.CurrentKeyId, plain),
                stored => protector.Unprotect(keyRing.CurrentKeyId, stored));
            builder.Entity<IdentityUserToken<Guid>>().Property(t => t.Value).HasConversion(converter);
        }
        builder.Entity<PanelUser>(b =>
        {
            b.Property(u => u.DisplayName).HasMaxLength(200);
            b.Property(u => u.Source).HasMaxLength(16).HasDefaultValue(PanelUserSource.Local);
        });
    }
}

/// <summary>Where the panel's PostgreSQL is. By default a Unix socket with peer authentication, so there is no password to keep.</summary>
public static class PanelDatabase
{
    public const string AppRole = "headscale-gui";
    public const string Name = "headscale_gui";

    /// <param name="owner">The role that owns the schema (used only by <c>migrate</c>, run by root as the postgres system user).</param>
    public static string ConnectionString(IConfiguration settings, bool owner = false)
    {
        var explicitString = settings["Panel:Database:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(explicitString) && !owner)
        {
            return explicitString;
        }
        var host = settings["Panel:Database:Host"] ?? "/var/run/postgresql";
        var role = owner ? settings["Panel:Database:OwnerRole"] ?? "postgres" : settings["Panel:Database:Role"] ?? AppRole;
        return $"Host={host};Database={settings["Panel:Database:Name"] ?? Name};Username={role}";
    }
}
