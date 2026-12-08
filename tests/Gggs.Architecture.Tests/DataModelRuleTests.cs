using System.Reflection;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Messaging;
using Gggs.Composition;
using Gggs.Data;
using Gggs.Modules.Identity.Domain.Users;
using Gggs.Modules.Platform.Domain.Audit;
using Gggs.Modules.Platform.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using NetArchTest.Rules;
using Shouldly;
using TestResult = NetArchTest.Rules.TestResult;

namespace Gggs.Architecture.Tests;

/// <summary>
/// Rules that keep the data model honest as modules are added.
/// <para>
/// Reviews catch most of this, but not on the Friday afternoon when someone adds a table in a
/// hurry. These run on every pull request against the real model the application builds.
/// </para>
/// </summary>
public sealed class DataModelRuleTests
{
    /// <summary>
    /// Mapped types that deliberately have no audit or soft-delete columns. Each entry is a decision,
    /// so adding one is a visible change in a pull request.
    /// </summary>
    private static readonly Dictionary<Type, string> AuditColumnExemptions = new()
    {
        [typeof(OutboxMessage)] = "Messaging bookkeeping: written and deleted by the dispatcher, never edited by a person.",
        [typeof(InboxMessage)] = "Deduplication bookkeeping keyed by message id.",
        [typeof(AuditLog)] =
            "The audit log is append-only: it is the record of who changed what, and is never edited or deleted.",
        [typeof(RecentPage)] =
            "A person's own recent menu pages, rewritten on every page they open: auditing them would bury the audit log in clicks.",
        [typeof(LicenceCopy)] = "A cache of the register's licence, rewritten on every read.",
    };

    [Fact]
    public void EveryMappedEntity_CarriesAuditAndSoftDeleteColumns()
    {
        List<string> offenders =
        [
            .. MappedEntityTypes()
                .Where(type => !AuditColumnExemptions.ContainsKey(type))
                .Where(type => type.Namespace?.StartsWith("OpenIddict", StringComparison.Ordinal) != true)
                .Where(type => !typeof(IAuditable).IsAssignableFrom(type) || !typeof(ISoftDeletable).IsAssignableFrom(type))
                .Select(type => type.FullName!)
        ];

        offenders.ShouldBeEmpty(
            $"these entities cannot answer 'who changed this': {string.Join(", ", offenders)}. " +
            "If that is deliberate, add it to AuditColumnExemptions with the reason.");
    }

    [Fact]
    public void NoTable_HasATenantColumn()
    {
        // One installation serves one customer (ADR-0014): a TenantId column would be a filter
        // nothing applies, and a sign the multi-tenant design is creeping back.
        using AppDbContext context = TestDbContextFactory.CreateForModelInspection();

        List<string> offenders =
        [
            .. context.Model.GetEntityTypes()
                .SelectMany(entityType => entityType.GetProperties()
                    .Where(property => property.Name.Equals("TenantId", StringComparison.OrdinalIgnoreCase))
                    .Select(property => $"{entityType.DisplayName()}.{property.Name}"))
        ];

        offenders.ShouldBeEmpty($"tables with a TenantId: {string.Join(", ", offenders)}");
    }

    [Fact]
    public void NoTable_LandsInTheDefaultSchema()
    {
        // Every module owns a schema; a table in dbo is one that forgot to say whose it is.
        using AppDbContext context = TestDbContextFactory.CreateForModelInspection();

        List<string> offenders =
        [
            .. context.Model.GetEntityTypes()
                .Where(entityType => !entityType.IsOwned() && entityType.GetTableName() is not null)
                .Where(entityType => (entityType.GetSchema() ?? AppDbContext.FallbackSchema) == AppDbContext.FallbackSchema)
                .Select(entityType => entityType.DisplayName())
        ];

        offenders.ShouldBeEmpty($"tables with no module schema: {string.Join(", ", offenders)}");
    }

    [Fact]
    public void TheModel_HasNoChangesMissingAMigration()
    {
        // A model change without a migration means the database the application expects is not the
        // one any environment will have.
        using AppDbContext context = TestDbContextFactory.CreateForModelInspection();

        context.Database.HasPendingModelChanges().ShouldBeFalse(
            "the model has changed since the last migration; add one with dotnet ef migrations add.");
    }

    [Fact]
    public void Modules_NeverDeclareTheirOwnDbContext()
    {
        // One database, one context (ADR-12). A module-local context would split the unit of work
        // and escape the shared conventions. The one exception is not this database at all: the
        // the GGGSPlatform database (the platform console's), owned by another repository, read through its own context.
        foreach (Assembly module in ModuleCatalog.ModelAssemblies)
        {
            Types.InAssembly(module).That().Inherit(typeof(DbContext)).GetTypes()
                .Where(type => type != typeof(Gggs.Modules.Platform.Infrastructure.PlatformCatalogDbContext))
                .ShouldBeEmpty($"{module.GetName().Name} declares its own DbContext; use AppDbContext and an IModuleModel.");
        }
    }

    [Fact]
    public void DomainLayer_DoesNotDependOnPersistenceOrHttp()
    {
        TestResult buildingBlock = Types.InAssembly(typeof(Entity).Assembly)
            .Should()
            .NotHaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "System.Data")
            .GetResult();

        buildingBlock.IsSuccessful.ShouldBeTrue($"domain primitives must stay free of infrastructure: {Describe(buildingBlock)}");

        foreach (Assembly module in ModuleCatalog.ModelAssemblies)
        {
            TestResult result = Types.InAssembly(module)
                .That()
                .ResideInNamespaceContaining(".Domain")
                .Should()
                .NotHaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Gggs.Data")
                .GetResult();

            result.IsSuccessful.ShouldBeTrue(
                $"{module.GetName().Name}: domain types must stay free of infrastructure: {Describe(result)}");
        }
    }

    private static IEnumerable<Type> MappedEntityTypes()
    {
        using AppDbContext context = TestDbContextFactory.CreateForModelInspection();

        return
        [
            .. context.Model.GetEntityTypes()
                .Where(entityType => !entityType.IsOwned())
                .Select(entityType => entityType.ClrType)
                .Distinct(),
        ];
    }

    private static string Describe(TestResult result)
        => result.FailingTypeNames is null ? "none" : string.Join(", ", result.FailingTypeNames);
}
