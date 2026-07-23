using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace WineDb.Core;

/// <summary>Design-time only: lets `dotnet ef migrations add` work with Core as the startup project.
/// Runtime connection strings come from each app's configuration, not from here.</summary>
public class WineDbContextFactory : IDesignTimeDbContextFactory<WineDbContext>
{
    public WineDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("WINEDB_CONNECTION")
                         ?? DbDefaults.LocalConnectionString;

        var options = new DbContextOptionsBuilder<WineDbContext>()
            .UseSqlServer(connection)
            .Options;

        return new WineDbContext(options);
    }
}

public static class DbDefaults
{
    /// <summary>Matches docker-compose.yml. Local-only container, never deployed.</summary>
    public const string LocalConnectionString =
        "Server=localhost,1433;Database=WineDb;User Id=sa;Password=WineDb!Local1;TrustServerCertificate=True;Encrypt=False";
}
