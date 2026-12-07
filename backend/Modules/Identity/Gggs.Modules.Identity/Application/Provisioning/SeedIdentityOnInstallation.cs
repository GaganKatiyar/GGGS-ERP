using Gggs.Modules.Platform.Contracts;
using Microsoft.Extensions.Logging;

namespace Gggs.Modules.Identity.Application.Provisioning;

/// <summary>Gives the installation its roles and invites its first administrator, when one is named.</summary>
internal sealed class SeedIdentityOnInstallation(
    IdentitySeedingService seeding,
    ILogger<SeedIdentityOnInstallation> logger) : IInstallationSeeder
{
    public async Task SeedAsync(InstallationSeedContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        IdentitySeedingResult result = await seeding.SeedAsync(context.AdministratorEmail, cancellationToken);

        logger.LogInformation(
            "Identity seeded: {RolesCreated} role(s) created, {RolesAlreadyPresent} already present.",
            result.RolesCreated,
            result.RolesAlreadyPresent);
    }
}
