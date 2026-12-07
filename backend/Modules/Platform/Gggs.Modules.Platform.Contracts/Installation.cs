namespace Gggs.Modules.Platform.Contracts;

/// <summary>What a seeder is told when an installation is set up.</summary>
/// <param name="AdministratorEmail">
/// The first administrator to invite, when the installation is being set up for the first time
/// (<c>Gggs.Worker --init admin@customer.com</c>). Null when the defaults are only being topped up.
/// </param>
public sealed record InstallationSeedContext(string? AdministratorEmail);

/// <summary>
/// Gives a new installation a module's defaults: roles, leave types, workflow definitions,
/// notification templates and so on. Registered by each module as <c>IInstallationSeeder</c> and run,
/// one after another, by the worker's <c>--init</c> command and by the development seed tool.
/// <para>
/// Must be idempotent: setting up is re-run by hand when a step fails, so a seeder adds only what is
/// missing and never changes what an administrator has already edited.
/// </para>
/// </summary>
public interface IInstallationSeeder
{
    Task SeedAsync(InstallationSeedContext context, CancellationToken cancellationToken = default);
}
