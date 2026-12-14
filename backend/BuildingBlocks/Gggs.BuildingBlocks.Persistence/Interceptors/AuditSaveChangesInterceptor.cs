using System.Text.Json;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Application.Hosting;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Gggs.BuildingBlocks.Persistence.Interceptors;

/// <summary>
/// Stamps the audit and soft-delete columns on save, and stages one
/// <see cref="AuditEntryIntegrationEvent"/> per change to a business entity.
/// <para>
/// These columns are set here rather than in domain code for two reasons: a handler cannot forget
/// them, and a handler cannot forge them either.
/// </para>
/// <para>
/// The audit event is written straight to <c>context</c>'s own outbox table rather than through
/// <c>IIntegrationEventPublisher</c>: that port is registered from a factory that resolves this
/// same <c>TDbContext</c>, and injecting it into this interceptor's constructor would ask the
/// container to build the very <c>DbContext</c> whose interceptor list is still being assembled -
/// a real cycle, not just an awkward one. Using the <c>context</c> the interceptor is already
/// handed avoids it entirely, at the cost of duplicating a few lines of envelope construction that
/// <see cref="OutboxIntegrationEventPublisher"/> also does.
/// </para>
/// </summary>
public sealed class AuditSaveChangesInterceptor(
    ICurrentUser currentUser,
    GggsPlatformOptions platformOptions,
    TimeProvider timeProvider)
    : SaveChangesInterceptor
{
    /// <summary>
    /// Columns every auditable entity carries that add nothing an audit reader does not already
    /// get from the record's own envelope (actor, occurred date) or its Action - recording
    /// them in the diff too would just repeat the same four values on every single row.
    /// </summary>
    private static readonly HashSet<string> ExcludedPropertyNames =
    [
        nameof(IAuditable.CreatedBy),
        nameof(IAuditable.CreatedDate),
        nameof(IAuditable.ModifiedBy),
        nameof(IAuditable.ModifiedDate),
        nameof(ISoftDeletable.IsDeleted),
        nameof(ISoftDeletable.DeletedBy),
        nameof(ISoftDeletable.DeletedDate),
        nameof(IConcurrencyAware.RowVersion),

        // No [Sensitive] attribute system exists yet (architecture.md §16.1 describes one); these
        // two are excluded by name as a pragmatic stand-in until it does, rather than letting a
        // credential hash into the audit trail because nobody built the general mechanism yet.
        "PasswordHash",
        "SecurityStamp",
    ];

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        Guid actingUserId = currentUser.IsAuthenticated ? currentUser.UserId : SystemUsers.System;

        // A snapshot: entries added below (the audit outbox rows themselves) must not be walked
        // again as if they were more business changes to audit.
        List<EntityEntry> entries = [.. context.ChangeTracker.Entries()];

        foreach (EntityEntry entry in entries)
        {
            EntityState originalState = entry.State;

            switch (entry.State)
            {
                case EntityState.Added:
                    SetIfPresent(entry, nameof(IAuditable.CreatedBy), actingUserId);
                    SetIfPresent(entry, nameof(IAuditable.CreatedDate), now);
                    break;

                case EntityState.Modified:
                    SetIfPresent(entry, nameof(IAuditable.ModifiedBy), actingUserId);
                    SetIfPresent(entry, nameof(IAuditable.ModifiedDate), now);
                    PreventCreatedColumnTampering(entry);

                    // A soft delete made by setting IsDeleted directly records who and when, as a Remove does.
                    if (entry.Entity is ISoftDeletable && entry.Properties.Any(property => property.Metadata.Name == nameof(ISoftDeletable.IsDeleted))
                        && entry.Property(nameof(ISoftDeletable.IsDeleted)) is { IsModified: true, CurrentValue: true })
                    {
                        SetIfPresent(entry, nameof(ISoftDeletable.DeletedBy), actingUserId);
                        SetIfPresent(entry, nameof(ISoftDeletable.DeletedDate), now);
                    }

                    break;

                case EntityState.Deleted when entry.Entity is ISoftDeletable:
                    // HR data is never hard-deleted by application code: statutory retention,
                    // audit trails and "who changed this" all depend on the row surviving.
                    entry.State = EntityState.Modified;
                    SetIfPresent(entry, nameof(ISoftDeletable.IsDeleted), true);
                    SetIfPresent(entry, nameof(ISoftDeletable.DeletedBy), actingUserId);
                    SetIfPresent(entry, nameof(ISoftDeletable.DeletedDate), now);
                    SetIfPresent(entry, nameof(IAuditable.ModifiedBy), actingUserId);
                    SetIfPresent(entry, nameof(IAuditable.ModifiedDate), now);
                    break;

                default:
                    break;
            }

            // Business aggregates only: bookkeeping rows (outbox, inbox, audit log, recent pages)
            // are not themselves worth an audit entry.
            if (entry.Entity is AuditedAggregateRoot)
            {
                StageAuditEntry(context, entry, originalState, now);
            }
        }
    }

    /// <summary>
    /// Builds and stages one audit outbox message for this entity's change, unless nothing
    /// business-relevant actually changed (a save that only touched <see cref="ExcludedPropertyNames"/>
    /// writes no row - there is nothing there worth reading back).
    /// </summary>
    private void StageAuditEntry(DbContext context, EntityEntry entry, EntityState originalState, DateTime now)
    {
        string action = originalState switch
        {
            EntityState.Added => "Created",
            EntityState.Deleted => "Deleted",
            EntityState.Modified => "Modified",
            _ => null!,
        };

        if (action is null)
        {
            return;
        }

        Dictionary<string, object?>? oldValues = null;
        Dictionary<string, object?>? newValues = null;
        List<string>? changedFields = null;

        foreach (PropertyEntry property in entry.Properties)
        {
            string name = property.Metadata.Name;
            if (ExcludedPropertyNames.Contains(name))
            {
                continue;
            }

            switch (originalState)
            {
                case EntityState.Added:
                    (newValues ??= [])[name] = property.CurrentValue;
                    break;

                case EntityState.Deleted:
                    (oldValues ??= [])[name] = property.OriginalValue;
                    break;

                default: // Modified
                    if (!property.IsModified)
                    {
                        continue;
                    }

                    (changedFields ??= []).Add(name);
                    (oldValues ??= [])[name] = property.OriginalValue;
                    (newValues ??= [])[name] = property.CurrentValue;
                    break;
            }
        }

        if (action == "Modified" && changedFields is null or { Count: 0 })
        {
            // Everything that changed was bookkeeping the reader already gets from the envelope.
            return;
        }

        string entityId = entry.Metadata.FindPrimaryKey()?.Properties is [{ } keyProperty]
            ? entry.Property(keyProperty.Name).CurrentValue?.ToString() ?? "unknown"
            : "unknown";

        var auditEvent = new AuditEntryIntegrationEvent(
            platformOptions.ServiceName,
            action,
            entry.Entity.GetType().Name,
            entityId,
            Serialize(oldValues),
            Serialize(newValues),
            changedFields is { Count: > 0 } ? string.Join(',', changedFields) : null,
            currentUser.IsAuthenticated ? currentUser.UserId : null,
            currentUser.CorrelationId);

        var envelope = new MessageEnvelope
        {
            MessageId = auditEvent.MessageId,
            MessageType = MessageTypeName.For<AuditEntryIntegrationEvent>(),
            SchemaVersion = auditEvent.SchemaVersion,
            OccurredDate = now,
            CorrelationId = currentUser.CorrelationId,
            ActorUserId = currentUser.IsAuthenticated ? currentUser.UserId : null,
            Payload = JsonSerializer.Serialize(auditEvent, OutboxIntegrationEventPublisher.SerializerOptions),
        };

        context.Set<OutboxMessage>().Add(OutboxMessage.Create(envelope, now));
    }

    private static string? Serialize(Dictionary<string, object?>? values)
        => values is null ? null : JsonSerializer.Serialize(values);

    /// <summary>Creation metadata is immutable; silently restore it rather than trusting the update.</summary>
    private static void PreventCreatedColumnTampering(EntityEntry entry)
    {
        foreach (string column in (string[])[nameof(IAuditable.CreatedBy), nameof(IAuditable.CreatedDate)])
        {
            PropertyEntry? property = FindProperty(entry, column);
            if (property?.IsModified == true)
            {
                property.CurrentValue = property.OriginalValue;
                property.IsModified = false;
            }
        }
    }

    private static void SetIfPresent(EntityEntry entry, string propertyName, object? value)
    {
        PropertyEntry? property = FindProperty(entry, propertyName);
        if (property is not null)
        {
            property.CurrentValue = value;
        }
    }

    private static PropertyEntry? FindProperty(EntityEntry entry, string propertyName)
        => entry.Metadata.FindProperty(propertyName) is null ? null : entry.Property(propertyName);
}
