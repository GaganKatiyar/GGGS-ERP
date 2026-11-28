using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Data;
using Gggs.Modules.Sales.Domain;
using Gggs.Modules.Sales.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Sales.Application;

/// <summary>The booking form's fields: which standard ones are asked, and the organisation's own fields.</summary>
internal sealed class FormFieldService(AppDbContext dbContext)
{
    public async Task<IReadOnlyList<FormFieldItem>> ListAsync(bool includeRemoved, CancellationToken cancellationToken)
    {
        List<FormField> fields = await LoadAsync(cancellationToken);
        return [.. fields.Where(field => includeRemoved || !field.IsRemoved).OrderBy(field => field.SortOrder).Select(ToItem)];
    }

    /// <summary>The fields as the booking rules read them: built-in ones topped up for organisations created before a field existed.</summary>
    public async Task<List<FormField>> LoadAsync(CancellationToken cancellationToken)
    {
        List<FormField> fields = await dbContext.FormFields.Where(field => field.Form == BookingFormDefaults.Form).ToListAsync(cancellationToken);
        fields.RemoveAll(field => BookingFormDefaults.Retired.Contains(field.Key));
        HashSet<string> keys = [.. fields.Select(field => field.Key)];
        List<FormField> missing = [.. BookingFormDefaults.Fields().Where(field => !keys.Contains(field.Key))];
        if (missing.Count > 0)
        {
            dbContext.FormFields.AddRange(missing);
            await dbContext.SaveChangesAsync(cancellationToken);
            fields.AddRange(missing);
        }

        return fields;
    }

    public async Task<IReadOnlyList<FormFieldItem>> ConfigureAsync(Guid id, FormFieldConfigBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        FormField field = await FindAsync(id, cancellationToken);
        field.Configure(body.Visible, body.Required);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ListAsync(includeRemoved: true, cancellationToken);
    }

    public async Task<IReadOnlyList<FormFieldItem>> SaveAsync(Guid? id, FormFieldBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (id is { } fieldId)
        {
            FormField field = await FindAsync(fieldId, cancellationToken);
            field.Edit(body.Section, body.Label, body.Type, body.Required, body.Help, body.ListCode, body.Options);
        }
        else
        {
            List<FormField> fields = await LoadAsync(cancellationToken);
            int order = fields.Count == 0 ? 10 : fields.Max(field => field.SortOrder) + 10;
            dbContext.FormFields.Add(FormField.Custom(BookingFormDefaults.Form, Guid.CreateVersion7(), body.Section, body.Label, body.Type, body.Required, body.Help, body.ListCode, body.Options, order));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await ListAsync(includeRemoved: true, cancellationToken);
    }

    public async Task<IReadOnlyList<FormFieldItem>> RemoveAsync(Guid id, bool remove, CancellationToken cancellationToken)
    {
        FormField field = await FindAsync(id, cancellationToken);
        if (remove)
        {
            field.Remove();
        }
        else
        {
            field.Restore();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await ListAsync(includeRemoved: true, cancellationToken);
    }

    private async Task<FormField> FindAsync(Guid id, CancellationToken cancellationToken)
        => await dbContext.FormFields.FirstOrDefaultAsync(field => field.Id == id && field.Form == BookingFormDefaults.Form, cancellationToken)
            ?? throw new NotFoundException(nameof(FormField), id);

    private static FormFieldItem ToItem(FormField field)
        => new(field.Id, field.Key, field.Section, field.Label, field.Kind, field.Type, field.Required, field.Visible, field.SortOrder, field.Help, field.ListCode, field.Options, field.IsRemoved);
}
