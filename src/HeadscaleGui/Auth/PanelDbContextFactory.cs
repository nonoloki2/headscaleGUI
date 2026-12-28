using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HeadscaleGui.Auth;

/// <summary>Only for <c>dotnet ef</c>: it never connects, it just needs to know the provider.</summary>
public sealed class PanelDbContextFactory : IDesignTimeDbContextFactory<PanelDbContext>
{
    public PanelDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PanelDbContext>().UseNpgsql("Host=/var/run/postgresql;Database=design").Options);
}
