using System.Net;
using Gggs.Data;
using Gggs.Modules.Documents.Contracts;
using Gggs.Modules.Documents.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Documents.Application;

/// <summary>Letters for other modules, generated the same way as from the documents screen.</summary>
internal sealed class LetterGenerator(DocumentService documents) : ILetterGenerator
{
    public Task<Guid> GenerateAsync(Guid employeeId, string templateCode, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken = default)
        => documents.GenerateByCodeAsync(employeeId, templateCode, values, cancellationToken);
}

/// <summary>Files another module's documents the same way as an upload from the documents screen.</summary>
internal sealed class EmployeeDocumentFiling(DocumentService documents) : IEmployeeDocumentFiling
{
    public Task<Guid> FileAsync(EmployeeFile file, CancellationToken cancellationToken = default) => documents.FileForEmployeeAsync(file, cancellationToken);
}

/// <summary>Fills a template in without filing it, for letters another module keeps itself.</summary>
internal sealed class LetterTemplates(AppDbContext dbContext) : ILetterTemplates
{
    public async Task<RenderedLetter?> RenderAsync(string templateCode, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        var template = await dbContext.DocumentTemplates.AsNoTracking()
            .Where(row => row.Code == templateCode && row.IsActive)
            .Select(row => new { row.Name, row.Body })
            .FirstOrDefaultAsync(cancellationToken);
        if (template is null)
        {
            return null;
        }

        string title = values.TryGetValue("title", out string? given) && !string.IsNullOrWhiteSpace(given) ? given : template.Name;
        string page = $"<!doctype html><html><head><meta charset=\"utf-8\"><title>{WebUtility.HtmlEncode(title)}</title></head><body>{DocumentService.FillTemplate(template.Body, values)}</body></html>";
        return new RenderedLetter(template.Name, page);
    }
}
