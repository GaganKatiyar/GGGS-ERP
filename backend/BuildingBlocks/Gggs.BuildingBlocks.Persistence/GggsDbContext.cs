using Gggs.BuildingBlocks.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Gggs.BuildingBlocks.Persistence;

/// <summary>Names of the global query filters, so a query can waive one by name.</summary>
public static class QueryFilters
{
    /// <summary>Hides soft-deleted rows.</summary>
    public const string SoftDelete = "SoftDelete";
}

/// <summary>
/// Base context for the database. It applies the soft-delete filter and the column conventions to
/// all entities, so no query or table has to remember them.
/// </summary>
public abstract class GggsDbContext(DbContextOptions options)
    : DbContext(options), IUnitOfWork
{
    /// <summary>The schema that owns this service's tables, for example <c>emp</c> or <c>leave</c>.</summary>
    protected abstract string DefaultSchema { get; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(DefaultSchema);

        base.OnModelCreating(modelBuilder);

        // Conventions run last so they also cover entities configured by the derived context.
        modelBuilder.ApplyGggsConventions();
    }

    public async Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        // The execution strategy owns the retry loop, so a transient failure retries the whole
        // transaction rather than replaying half of it.
        IExecutionStrategy strategy = Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async ct =>
        {
            await using IDbContextTransaction transaction = await Database.BeginTransactionAsync(ct);
            T result = await operation(ct);
            await transaction.CommitAsync(ct);
            return result;
        }, cancellationToken);
    }
}
