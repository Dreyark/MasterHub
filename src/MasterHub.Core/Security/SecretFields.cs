namespace MasterHub.Core.Security;

/// <summary>What goes to disk for a password or token.</summary>
internal static class SecretFields
{
    /// <summary>
    /// The value encrypted. An empty value normally clears the field, except when the file holds an encrypted value this
    /// Windows account cannot read (a profile copied from another PC): the app shows that field as empty, and saving it
    /// must not destroy what is stored.
    /// </summary>
    public static string? Seal(ISecretProtectionService secrets, string? plain, string? stored)
    {
        if (!string.IsNullOrEmpty(plain)) return secrets.Protect(plain);
        if (stored != null && secrets.IsProtected(stored) && string.IsNullOrEmpty(secrets.Unprotect(stored))) return stored;
        return plain;
    }
}
