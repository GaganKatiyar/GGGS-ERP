using Gggs.Composition;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Gggs.Data.Migrations;

/// <summary>
/// Design-time factory for <c>dotnet ef</c>, built from the same module catalog the hosts use so a
/// migration always describes the database the application actually expects.
/// </summary>
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        // Migrations change the schema, so they run as the owner login, never the app's (see
        // infra/sql/peopleos-logins.sql).
        string connectionString = Environment.GetEnvironmentVariable("GGGS_APP_DB")
            ?? "Server=localhost;Database=peopleos;User ID=gggs_admin;Password=user149;TrustServerCertificate=True;Encrypt=False";

        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connectionString, DataExtensions.ConfigureSqlServer)
            .Options;

        return new AppDbContext(options, new ModelAssemblies(ModuleCatalog.ModelAssemblies));
    }
}
