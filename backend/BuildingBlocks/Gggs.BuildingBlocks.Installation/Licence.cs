using Gggs.BuildingBlocks.Domain.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Gggs.BuildingBlocks.Installation;

/// <summary>The customer's licence is suspended or ended: nobody may use the installation.</summary>
public sealed class LicenceUnavailableException(CustomerStatus status)
    : GggsException(
        status is CustomerStatus.Suspended ? "LICENCE_SUSPENDED" : "LICENCE_UNAVAILABLE",
        status is CustomerStatus.Suspended
            ? "This organisation's licence is suspended. Please contact GGGS."
            : $"This organisation's licence is not active (status: {status}). Please contact GGGS.")
{
    public CustomerStatus Status { get; } = status;
}

/// <summary>A module the licence does not include.</summary>
public sealed class FeatureNotEnabledException(string featureCode)
    : GggsException("FEATURE_NOT_ENABLED", $"Feature '{featureCode}' is not included in this organisation's licence.")
{
    public string FeatureCode { get; } = featureCode;
}

/// <summary>
/// Refuses signed-in requests while the licence is not operational. Anonymous endpoints (health,
/// sign-in pages, the careers portal) still answer, so the site can say why it is closed.
/// </summary>
public sealed class LicenceMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IOrganisation organisation)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            OrganisationInfo info = await organisation.GetAsync(context.RequestAborted);
            if (!info.IsOperational)
            {
                throw new LicenceUnavailableException(info.Status);
            }
        }

        await next(context);
    }
}

public static class InstallationExtensions
{
    /// <summary>
    /// The installation's own settings and the organisation clock. <see cref="IOrganisation"/> itself
    /// is registered by the Platform module, which reads the register.
    /// </summary>
    public static IServiceCollection AddGggsInstallation(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<InstallationOptions>()
            .Bind(configuration.GetSection(InstallationOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.CustomerCode), $"{InstallationOptions.SectionName}:CustomerCode is required.")
            .ValidateOnStart();
        services.TryAddScoped<IOrganisationClock, OrganisationClock>();
        return services;
    }

    /// <summary>Stops signed-in use while the licence is suspended or ended.</summary>
    public static IApplicationBuilder UseGggsLicenceCheck(this IApplicationBuilder app)
        => app.UseMiddleware<LicenceMiddleware>();
}
