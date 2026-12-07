using Gggs.Data;
using Gggs.Modules.Platform.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gggs.Modules.Platform.Application.Setup;

/// <summary>What setting up gave: each seeder's name, and its error when it failed.</summary>
public sealed record InstallationSetupResult(IReadOnlyList<(string Seeder, string? Error)> Steps)
{
    public bool Succeeded => Steps.All(step => step.Error is null);
}

/// <summary>
/// Gives the installation every module's defaults by running each <see cref="IInstallationSeeder"/>,
/// and invites the first administrator. Used by <c>Gggs.Worker --init</c> and the development seed tool.
/// <para>
/// Each seeder runs in its own scope and transaction, so one failing neither rolls back nor stops
/// the rest; the seeders are idempotent, so running setup again finishes what failed.
/// </para>
/// </summary>
public sealed class InstallationSetup(IServiceScopeFactory scopeFactory, ILogger<InstallationSetup> logger)
{
    public async Task<InstallationSetupResult> RunAsync(string? administratorEmail, CancellationToken cancellationToken = default)
    {
        var context = new InstallationSeedContext(string.IsNullOrWhiteSpace(administratorEmail) ? null : administratorEmail.Trim());

        List<Type> seederTypes;
        await using (AsyncServiceScope probe = scopeFactory.CreateAsyncScope())
        {
            seederTypes = [.. probe.ServiceProvider.GetServices<IInstallationSeeder>().Select(seeder => seeder.GetType())];
        }

        var steps = new List<(string, string?)>();
        foreach (Type seederType in seederTypes)
        {
            string name = seederType.Name;
            try
            {
                await RunOneAsync(seederType, context, cancellationToken);
                steps.Add((name, null));
                logger.LogInformation("Setup step {Seeder} done.", name);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                steps.Add((name, exception.Message));
                logger.LogError(exception, "Setup step {Seeder} failed.", name);
            }
        }

        return new InstallationSetupResult(steps);
    }

    private async Task RunOneAsync(Type seederType, InstallationSeedContext context, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        AppDbContext database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        IInstallationSeeder seeder = scope.ServiceProvider.GetServices<IInstallationSeeder>().First(candidate => candidate.GetType() == seederType);

        IExecutionStrategy strategy = database.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async ct =>
        {
            await using IDbContextTransaction transaction = await database.Database.BeginTransactionAsync(ct);
            await seeder.SeedAsync(context, ct);
            await database.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }, cancellationToken);
    }
}
