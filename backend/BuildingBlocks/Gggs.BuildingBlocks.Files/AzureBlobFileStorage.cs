using System.Security.Cryptography;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gggs.BuildingBlocks.Files;

/// <summary>Settings for the Azure Blob adapter.</summary>
public sealed class BlobStorageOptions
{
    public const string SectionName = "Gggs:Storage:Blob";

    /// <summary>
    /// The installation's own container, for example <c>gggs-files</c>: one per customer, so a
    /// customer's files are a single object to delete at offboarding and to lifecycle-manage.
    /// </summary>
    public string Container { get; set; } = string.Empty;
}

/// <summary>Cloud document storage on Azure Blob Storage, in the installation's own container.</summary>
public sealed class AzureBlobFileStorage(
    BlobServiceClient serviceClient,
    IOptions<BlobStorageOptions> options,
    ILogger<AzureBlobFileStorage> logger) : IFileStorage
{
    private BlobContainerClient Container => serviceClient.GetBlobContainerClient(options.Value.Container);

    public async Task<StoredFile> SaveAsync(FileToStore file, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        string storageKey = StorageKey.Sanitize(file.RelativeKey);
        BlobContainerClient containerClient = Container;

        // Private by default. A public container would make every URL a data breach.
        await containerClient.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);

        BlobClient blob = containerClient.GetBlobClient(storageKey);

        BlobUploadOptions uploadOptions = new()
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = file.ContentType },
            Metadata = file.Metadata.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
            // Refuse to silently overwrite: new versions get their own key.
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
        };

        // Hash while uploading rather than reading the blob back afterwards. The CryptoStream is
        // disposed before the hash is read, so the final block has been processed.
        using SHA256 hasher = SHA256.Create();
        await using (var hashing = new CryptoStream(file.Content, hasher, CryptoStreamMode.Read, leaveOpen: true))
        {
            await blob.UploadAsync(hashing, uploadOptions, cancellationToken);
        }

        BlobProperties properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);

        logger.LogInformation("Stored blob {StorageKey} ({SizeBytes} bytes).", storageKey, properties.ContentLength);
        return new StoredFile(storageKey, properties.ContentLength, Convert.ToHexStringLower(hasher.Hash!));
    }

    public async Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        try
        {
            return await GetBlobClient(storageKey).OpenReadAsync(cancellationToken: cancellationToken);
        }
        catch (RequestFailedException missing) when (missing.Status == 404)
        {
            logger.LogWarning("Stored blob {StorageKey} is missing.", storageKey);
            throw new NotFoundException("File", storageKey);
        }
    }

    public async Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default)
        => await GetBlobClient(storageKey).ExistsAsync(cancellationToken);

    public async Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
        => await GetBlobClient(storageKey).DeleteIfExistsAsync(
            DeleteSnapshotsOption.IncludeSnapshots,
            cancellationToken: cancellationToken);

    /// <summary>
    /// A read-only SAS for one blob, valid for minutes, forcing an attachment download with the
    /// original file name. Scoped to a single blob rather than the container, so a leaked link
    /// exposes one document and not the whole archive.
    /// </summary>
    public Task<Uri?> TryCreateDownloadLinkAsync(
        string storageKey,
        TimeSpan validFor,
        string downloadFileName,
        CancellationToken cancellationToken = default)
    {
        BlobClient blob = GetBlobClient(storageKey);

        if (!blob.CanGenerateSasUri)
        {
            // Managed identity without a user delegation key: stream through the API instead.
            return Task.FromResult<Uri?>(null);
        }

        BlobSasBuilder sas = new(BlobSasPermissions.Read, DateTimeOffset.UtcNow.Add(validFor))
        {
            BlobContainerName = blob.BlobContainerName,
            BlobName = blob.Name,
            Resource = "b",
            // Small backdate to tolerate clock skew between our host and storage.
            StartsOn = DateTimeOffset.UtcNow.AddMinutes(-2),
            ContentDisposition = $"attachment; filename=\"{Path.GetFileName(downloadFileName)}\"",
        };

        return Task.FromResult<Uri?>(blob.GenerateSasUri(sas));
    }

    public async Task PurgeAllAsync(CancellationToken cancellationToken = default)
    {
        await Container.DeleteIfExistsAsync(cancellationToken: cancellationToken);
        logger.LogWarning("Purged the storage container {Container}.", options.Value.Container);
    }

    private BlobClient GetBlobClient(string storageKey)
        => Container.GetBlobClient(StorageKey.Sanitize(storageKey));
}
