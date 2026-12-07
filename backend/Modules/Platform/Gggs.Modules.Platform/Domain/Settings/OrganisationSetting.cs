using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Platform.Domain.Settings;

/// <summary>
/// One configuration value the organisation's administrators control, such as the working week or
/// a notification preference. Commercial entitlements deliberately live in the licence instead,
/// where an administrator cannot reach them.
/// </summary>
public sealed class OrganisationSetting : AuditedAggregateRoot
{
    private OrganisationSetting()
    {
        Module = null!;
        Key = null!;
        ValueJson = null!;
    }

    /// <summary>Owning module, e.g. <c>leave</c>, so settings screens can load only what they need.</summary>
    public string Module { get; private set; }

    public string Key { get; private set; }

    /// <summary>
    /// JSON, so a setting can be a flag, a number or a structure without a migration each time a
    /// module adds one.
    /// </summary>
    public string ValueJson { get; private set; }

    public static OrganisationSetting Create(string module, string key, string valueJson) => new()
    {
        Module = Guard.MaxLength(Guard.NotNullOrWhiteSpace(module).Trim().ToLowerInvariant(), 50),
        Key = Guard.MaxLength(Guard.NotNullOrWhiteSpace(key).Trim(), 100),
        ValueJson = Guard.NotNullOrWhiteSpace(valueJson),
    };

    public void SetValue(string valueJson)
        => ValueJson = Guard.NotNullOrWhiteSpace(valueJson);
}
