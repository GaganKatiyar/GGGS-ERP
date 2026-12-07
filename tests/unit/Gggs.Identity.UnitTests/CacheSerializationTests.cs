using System.Text.Json;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Security;
using Gggs.Modules.Identity.Infrastructure;
using Shouldly;

namespace Gggs.Identity.UnitTests;

/// <summary>
/// Round-trips every type that gets stored in the distributed cache.
/// <para>
/// This exists because the same mistake has been made twice. A type that cannot be deserialized -
/// an interface-typed collection, a constructor the serializer cannot bind - works perfectly while
/// the entry is served from memory, and fails the moment a second instance reads it from Redis.
/// The symptom is an authorization outage in production and nothing at all in development, so the
/// constraint is pinned here where it is cheap to discover.
/// </para>
/// </summary>
public sealed class CacheSerializationTests
{
    /// <summary>Matches what HybridCache uses by default.</summary>
    private static readonly JsonSerializerOptions Options = JsonSerializerOptions.Default;

    [Fact]
    public void APermissionSnapshotSurvivesTheCache()
    {
        PermissionSnapshot original = new(
            [
                new PermissionGrant { Code = "employee.profile.view", Scope = DataScope.Branch },
                new PermissionGrant { Code = "leave.request.approve", Scope = DataScope.AllReports, ScopeId = Guid.CreateVersion7() },
            ],
            PermissionVersion: 7);

        PermissionSnapshot restored = RoundTrip(original);

        restored.PermissionVersion.ShouldBe(7);
        restored.Grants.Count.ShouldBe(2);
        restored.Grants[0].Code.ShouldBe("employee.profile.view");
        restored.Grants[0].Scope.ShouldBe(DataScope.Branch);
    }

    [Fact]
    public void APermissionSetRebuiltFromASnapshotStillAnswersCorrectly()
    {
        // The behaviour has to survive the round trip, not just the data: case-insensitive lookup
        // is a property of the set, and a comparer does not travel through JSON.
        PermissionSnapshot restored = RoundTrip(new PermissionSnapshot(
            [new PermissionGrant { Code = "Employee.Profile.View", Scope = DataScope.Tenant }],
            1));

        PermissionSet permissions = new(restored.Grants, restored.PermissionVersion);

        permissions.Has("employee.profile.view").ShouldBeTrue();
        permissions.ScopeFor("EMPLOYEE.PROFILE.VIEW").ShouldBe(DataScope.Tenant);
    }

    [Fact]
    public void TheOrganisationSurvivesTheCache()
    {
        // Read on every signed-in request for the licence check, so a failure here would stop them all.
        OrganisationInfo original = new()
        {
            CustomerId = Guid.CreateVersion7(),
            Code = "acme",
            Name = "Acme Manufacturing",
            Status = CustomerStatus.Active,
            CountryCode = "IN",
            DefaultTimeZone = "Asia/Kolkata",
            DefaultCurrency = "INR",
            DefaultLocale = "en-IN",
            EnabledFeatures = ["CoreHr", "Payroll"],
            SeatLimit = 250,
        };

        OrganisationInfo restored = RoundTrip(original);

        restored.Code.ShouldBe("acme");
        restored.Status.ShouldBe(CustomerStatus.Active);
        restored.IsOperational.ShouldBeTrue();
        restored.SeatLimit.ShouldBe(250);
        restored.EnabledFeatures.ShouldContain("Payroll");

        // Case-insensitivity is implemented by explicit comparison for exactly this reason.
        restored.HasFeature("payroll").ShouldBeTrue();
    }

    private static T RoundTrip<T>(T value)
    {
        string json = JsonSerializer.Serialize(value, Options);
        return JsonSerializer.Deserialize<T>(json, Options)!;
    }
}
