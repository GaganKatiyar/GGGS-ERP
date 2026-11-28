using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Files;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.ProjectFinancials.Domain;
using Gggs.Modules.ProjectFinancials.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.ProjectFinancials.Application;

public sealed record BillingFileItem(Guid Id, string FileName, string ContentType, long SizeBytes, string? UploadedByName, DateTime UploadedOn);

public sealed record IncomingBillingFile(string FileName, long Length, Func<Stream> Open);

public sealed record BillingFileContent(Stream Content, string ContentType, string FileName);

/// <summary>
/// Support documents for a billing milestone: the customer-approved timesheet, or a screenshot from the customer's
/// time system. They belong to the milestone, so they are there before it is raised and stay for accounts after.
/// </summary>
internal sealed class BillingFileService(AppDbContext dbContext, IProjectPermissions projectPermissions, IFileStorage fileStorage, IEmployeeDirectory employees, ICurrentUser currentUser)
{
    private const long MaxFileBytes = 15 * 1024 * 1024;
    private const int MaxFiles = 10;

    public async Task<IReadOnlyList<BillingFileItem>> ListAsync(Guid projectId, Guid milestoneId, CancellationToken cancellationToken)
    {
        await EnsureAsync(projectId, cancellationToken, Permissions.Project.BillingRaise, Permissions.Project.FinancialsView, Permissions.Project.BillingApprove);
        return await ItemsAsync(milestoneId, cancellationToken);
    }

    internal async Task<IReadOnlyList<BillingFileItem>> ItemsAsync(Guid milestoneId, CancellationToken cancellationToken)
    {
        List<BillingAttachment> files = await dbContext.BillingAttachments.AsNoTracking().Where(file => file.MilestoneId == milestoneId).OrderBy(file => file.CreatedDate).ToListAsync(cancellationToken);
        List<Guid> uploaderIds = [.. files.Select(file => file.UploadedByEmployeeId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> names = uploaderIds.Count == 0 ? [] : (await employees.GetManyAsync(uploaderIds, cancellationToken)).ToDictionary(person => person.Id, person => person.DisplayName);
        return [.. files.Select(file => new BillingFileItem(file.Id, file.FileName, file.ContentType, file.SizeBytes, file.UploadedByEmployeeId is { } by ? names.GetValueOrDefault(by) : null, file.CreatedDate))];
    }

    public async Task<BillingFileItem> AttachAsync(Guid projectId, Guid milestoneId, IncomingBillingFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        await EnsureAsync(projectId, cancellationToken, Permissions.Project.BillingRaise, Permissions.Project.FinancialsManage);
        await EnsureOpenAsync(milestoneId, cancellationToken);
        if (file.Length is <= 0 or > MaxFileBytes)
        {
            throw new DomainRuleException("BILLING_FILE_SIZE", "Attach a file of up to 15 MB.");
        }

        if (await dbContext.BillingAttachments.CountAsync(row => row.MilestoneId == milestoneId, cancellationToken) >= MaxFiles)
        {
            throw new DomainRuleException("BILLING_FILE_COUNT", $"A billing milestone holds at most {MaxFiles} files.");
        }

        byte[] head = new byte[8];
        await using (Stream peek = file.Open())
        {
            int read = await peek.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken);
            head = head[..read];
        }

        string fileName = Path.GetFileName(file.FileName);
        string contentType = BillingFileKinds.ContentTypeOf(head, fileName)
            ?? throw new DomainRuleException("BILLING_FILE_TYPE", "Attach a PDF, Word, Excel, email or image file.");
        Guid id = Guid.CreateVersion7();
        StoredFile stored;
        await using (Stream content = file.Open())
        {
            stored = await fileStorage.SaveAsync(new FileToStore { Content = content, RelativeKey = $"billing/{milestoneId:N}/{id:N}", ContentType = contentType }, cancellationToken);
        }

        var attachment = BillingAttachment.Create(id, projectId, milestoneId, string.IsNullOrWhiteSpace(fileName) ? "file" : fileName, contentType, stored.SizeBytes, stored.StorageKey, currentUser.EmployeeId);
        dbContext.BillingAttachments.Add(attachment);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await fileStorage.DeleteAsync(stored.StorageKey, CancellationToken.None);
            throw;
        }

        return (await ItemsAsync(milestoneId, cancellationToken)).First(item => item.Id == id);
    }

    public async Task RemoveAsync(Guid projectId, Guid milestoneId, Guid fileId, CancellationToken cancellationToken)
    {
        await EnsureAsync(projectId, cancellationToken, Permissions.Project.BillingRaise, Permissions.Project.FinancialsManage);
        await EnsureOpenAsync(milestoneId, cancellationToken);
        BillingAttachment file = await dbContext.BillingAttachments.FirstOrDefaultAsync(row => row.Id == fileId && row.MilestoneId == milestoneId, cancellationToken)
            ?? throw new NotFoundException(nameof(BillingAttachment), fileId);
        dbContext.BillingAttachments.Remove(file);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<BillingFileContent> OpenAsync(Guid projectId, Guid milestoneId, Guid fileId, CancellationToken cancellationToken)
    {
        await EnsureAsync(projectId, cancellationToken, Permissions.Project.BillingRaise, Permissions.Project.FinancialsView, Permissions.Project.BillingApprove);
        BillingAttachment file = await dbContext.BillingAttachments.AsNoTracking().FirstOrDefaultAsync(row => row.Id == fileId && row.MilestoneId == milestoneId, cancellationToken)
            ?? throw new NotFoundException(nameof(BillingAttachment), fileId);
        return new BillingFileContent(await fileStorage.OpenReadAsync(file.StorageKey, cancellationToken), file.ContentType, file.FileName);
    }

    /// <summary>Files change until the billing is raised; after that only when it is sent back.</summary>
    private async Task EnsureOpenAsync(Guid milestoneId, CancellationToken cancellationToken)
    {
        bool locked = await dbContext.BillingRequests.AsNoTracking()
            .AnyAsync(row => row.MilestoneId == milestoneId && (row.Status == BillingRequestStatus.PendingApproval || row.Status == BillingRequestStatus.Approved || row.Status == BillingRequestStatus.Invoiced), cancellationToken);
        if (locked)
        {
            throw new DomainRuleException("BILLING_FILES_LOCKED", "This billing has been raised; its documents change only if the approver sends it back.");
        }
    }

    private async Task EnsureAsync(Guid projectId, CancellationToken cancellationToken, params string[] permissions)
    {
        foreach (string permission in permissions)
        {
            if (await projectPermissions.CanAsync(projectId, permission, cancellationToken))
            {
                return;
            }
        }

        throw new NotFoundException("Project", projectId);
    }
}

/// <summary>What a support file is, judged by its first bytes and confirmed by its extension.</summary>
internal static class BillingFileKinds
{
    public static string? ContentTypeOf(byte[] head, string fileName)
    {
        string extension = Path.GetExtension(fileName).ToLowerInvariant();
        bool Starts(params byte[] magic) => head.Length >= magic.Length && head.AsSpan(0, magic.Length).SequenceEqual(magic);
        if (Starts(0x25, 0x50, 0x44, 0x46))
        {
            return "application/pdf";
        }

        if (Starts(0x89, 0x50, 0x4E, 0x47))
        {
            return "image/png";
        }

        if (Starts(0xFF, 0xD8, 0xFF))
        {
            return "image/jpeg";
        }

        if (Starts(0x50, 0x4B, 0x03, 0x04))
        {
            return extension switch
            {
                ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                _ => null,
            };
        }

        if (Starts(0xD0, 0xCF, 0x11, 0xE0))
        {
            return extension switch
            {
                ".doc" => "application/msword",
                ".xls" => "application/vnd.ms-excel",
                ".msg" => "application/vnd.ms-outlook",
                _ => null,
            };
        }

        return extension switch
        {
            ".eml" => "message/rfc822",
            ".csv" => "text/csv",
            _ => null,
        };
    }
}
