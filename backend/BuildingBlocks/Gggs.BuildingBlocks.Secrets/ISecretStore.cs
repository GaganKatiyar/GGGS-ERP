namespace Gggs.BuildingBlocks.Secrets;

/// <summary>
/// Resolves secrets by name: organisation-wide provider credentials
/// (SMTP, SMS, bank SFTP), signing keys and encryption keys.
/// <para>
/// Nothing in the platform stores a secret value in configuration or in the database. Records hold
/// a secret <em>name</em>, and this port turns that into a value at the moment it is needed, which
/// keeps credentials out of backups, logs and screenshots of admin screens.
/// </para>
/// </summary>
public interface ISecretStore
{
    /// <summary>Throws when the secret does not exist; the caller cannot continue without it.</summary>
    Task<string> GetAsync(string secretName, CancellationToken cancellationToken = default);

    Task<string?> TryGetAsync(string secretName, CancellationToken cancellationToken = default);

    /// <summary>Creates or rotates a secret. Used by setup and rotation runbooks.</summary>
    Task SetAsync(string secretName, string secretValue, CancellationToken cancellationToken = default);

    Task DeleteAsync(string secretName, CancellationToken cancellationToken = default);
}

/// <summary>The named secret was not found in the configured store.</summary>
public sealed class SecretNotFoundException(string secretName)
    : InvalidOperationException($"Secret '{secretName}' was not found in the configured secret store.")
{
    public string SecretName { get; } = secretName;
}

