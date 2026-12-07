namespace Gggs.BuildingBlocks.Installation;

/// <summary>
/// Claim types issued by the Identity service. An installation serves one organisation, so no claim
/// says which organisation a token is for: the installation itself is the answer.
/// </summary>
public static class GggsClaims
{
    /// <summary>Employee record linked to the user, when there is one.</summary>
    public const string EmployeeId = "emp";

    /// <summary>Identity session, used to revoke access without waiting for token expiry.</summary>
    public const string SessionId = "sid";

    /// <summary>Permission version; bumping it invalidates the cached permission set.</summary>
    public const string PermissionVersion = "pv";

    /// <summary>User type: a person who signs in, or an API client.</summary>
    public const string UserType = "utyp";

    /// <summary>The user's own language preference, which wins over the organisation default. OIDC name.</summary>
    public const string Locale = "locale";

    /// <summary>The user's own IANA time zone, which wins over the organisation default. OIDC name.</summary>
    public const string TimeZone = "zoneinfo";

    /// <summary>Values the <see cref="UserType"/> claim takes.</summary>
    public static class UserTypes
    {
        /// <summary>
        /// A person who signs in. The value is kept as it was when installations served several
        /// organisations, so sessions issued before the change still read correctly.
        /// </summary>
        public const string TenantUser = "TenantUser";
    }
}
