using System.Linq.Expressions;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Gggs.BuildingBlocks.Persistence;

/// <summary>
/// Applies the storage conventions from the architecture to every entity automatically: the
/// soft-delete filter, rowversion concurrency and UTC timestamps. Doing it by convention means a
/// new table is auditable the moment it is added, without anyone having to remember the rules.
/// </summary>
public static class ModelBuilderExtensions
{
    public static ModelBuilder ApplyGggsConventions(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.IsOwned() || entityType.ClrType is null)
            {
                continue;
            }

            Type clrType = entityType.ClrType;

            if (typeof(ISoftDeletable).IsAssignableFrom(clrType))
            {
                ApplySoftDeleteFilter(modelBuilder, clrType);
            }

            if (typeof(IConcurrencyAware).IsAssignableFrom(clrType))
            {
                modelBuilder.Entity(clrType)
                    .Property(nameof(IConcurrencyAware.RowVersion))
                    .IsRowVersion();
            }

            ApplyColumnConventions(entityType);
        }

        return modelBuilder;
    }

    /// <summary>Soft-deleted rows stay out of every query unless a caller explicitly asks for them.</summary>
    private static void ApplySoftDeleteFilter(ModelBuilder modelBuilder, Type clrType)
    {
        ParameterExpression entity = Expression.Parameter(clrType, "e");
        UnaryExpression body = Expression.Not(Expression.Property(entity, nameof(ISoftDeletable.IsDeleted)));

        modelBuilder.Entity(clrType).HasQueryFilter(QueryFilters.SoftDelete, Expression.Lambda(body, entity));
    }

    private static void ApplyColumnConventions(IMutableEntityType entityType)
    {
        foreach (IMutableProperty property in entityType.GetProperties())
        {
            // Timestamps are UTC to the millisecond: datetime2(3) is enough for HR and indexes
            // better than the default datetime2(7).
            if (property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?))
            {
                property.SetColumnType("datetime2(3)");
            }

            // Money defaults that are safe for payroll; components that need more set their own.
            if ((property.ClrType == typeof(decimal) || property.ClrType == typeof(decimal?))
                && property.GetColumnType() is null)
            {
                property.SetPrecision(18);
                property.SetScale(2);
            }
        }
    }
}
