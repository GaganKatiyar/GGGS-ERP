using Gggs.BuildingBlocks.Messaging;

namespace Gggs.Modules.Documents.Contracts;

/// <summary>Counts other modules show next to a person, such as Employee 360's documents tab.</summary>
public interface IDocumentDirectory
{
    /// <summary>Active documents held for each employee.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountForEmployeesAsync(IEnumerable<Guid> employeeIds, CancellationToken cancellationToken = default);
}

/// <summary>
/// Who may read and add documents held for a record another module owns - a project, a client.
/// The owning module registers one per kind of record; Documents asks it rather than guessing,
/// so project documents follow project access and client documents follow client access.
/// </summary>
/// <summary>
/// Letters generated for an employee from a template on behalf of another module (Separation's
/// relieving and experience letters). The calling module has already decided the employee may have
/// one; the letter is filed in the employee's documents.
/// </summary>
public interface ILetterGenerator
{
    /// <summary>Generates the letter from the template with this code. Returns the new document's id.</summary>
    Task<Guid> GenerateAsync(Guid employeeId, string templateCode, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken = default);
}

/// <summary>A letter template filled in, as a page ready to store or show.</summary>
public sealed record RenderedLetter(string TemplateName, string Html);

/// <summary>
/// Letter templates filled in for a record Documents does not hold - a candidate's offer letter. The
/// calling module keeps the result; the template stays editable under Documents › Letter templates.
/// </summary>
public interface ILetterTemplates
{
    /// <summary>The active template with this code filled in with the values (each HTML-encoded); null when there is none.</summary>
    Task<RenderedLetter?> RenderAsync(string templateCode, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken = default);
}

/// <summary>A file another module made or received, to keep in an employee's documents.</summary>
public sealed record EmployeeFile(Guid EmployeeId, string DocumentTypeCode, string Title, string FileName, string ContentType, Stream Content, bool Generated, string? Note = null);

/// <summary>
/// Files documents in an employee's record for another module - the offer letter at hire. The calling
/// module has already decided the employee should have it. Stores the file and adds the rows only: the
/// caller saves, so the document lands with the rest of its change.
/// </summary>
public interface IEmployeeDocumentFiling
{
    /// <summary>Files the document under the active document type with this code. Returns the new document's id.</summary>
    Task<Guid> FileAsync(EmployeeFile file, CancellationToken cancellationToken = default);
}

public interface IDocumentOwnerAccess
{
    /// <summary>The kind of owner this answers for: <c>Project</c> or <c>Client</c>.</summary>
    string OwnerType { get; }

    Task<bool> CanReadAsync(Guid ownerId, CancellationToken cancellationToken = default);

    Task<bool> CanWriteAsync(Guid ownerId, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IEnumerable<Guid> ownerIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// The records of this kind the caller may read, for browsing documents across them; null means all of them.
    /// Closed (none) unless the owning module opts in.
    /// </summary>
    Task<IReadOnlyCollection<Guid>?> ReadableIdsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyCollection<Guid>?>(Array.Empty<Guid>());
}

/// <summary>A document was signed. A module that sent it for signature (onboarding, separation) reacts to this.</summary>
[MessageType("gggs.documents.signed")]
public sealed record DocumentSignedIntegrationEvent(Guid DocumentId, int VersionNumber, Guid SignerEmployeeId, DateTime SignedDate) : IntegrationEvent;
