namespace Gggs.BuildingBlocks.Files;

/// <summary>A file on its way into storage.</summary>
public sealed record FileToStore
{
    public required Stream Content { get; init; }

    /// <summary>
    /// Path within the installation's storage, for example
    /// <c>employee/{employeeId}/{documentGroupId}/v1/passport.pdf</c>. It is also the key stored.
    /// </summary>
    public required string RelativeKey { get; init; }

    public required string ContentType { get; init; }

    /// <summary>Written as blob metadata or a sidecar; useful when reconciling storage against the database.</summary>
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = new Dictionary<string, string>();
}

/// <summary>Where a stored file ended up, and what it hashed to.</summary>
public sealed record StoredFile(string StorageKey, long SizeBytes, string Sha256);

/// <summary>
/// Document storage. Each installation has its own storage root (a folder, or a blob container),
/// and every key is validated so it cannot escape it.
/// </summary>
public interface IFileStorage
{
    Task<StoredFile> SaveAsync(FileToStore file, CancellationToken cancellationToken = default);

    Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default);

    Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// A short-lived, single-file download link, or <c>null</c> when the backing store cannot issue
    /// one (the on-premise file share, for instance) and the API should stream the file itself.
    /// </summary>
    Task<Uri?> TryCreateDownloadLinkAsync(
        string storageKey,
        TimeSpan validFor,
        string downloadFileName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes every stored file. Used when a demo installation is reset, and at the end of a
    /// customer's offboarding.
    /// </summary>
    Task PurgeAllAsync(CancellationToken cancellationToken = default);
}
