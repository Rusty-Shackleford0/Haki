namespace Haki.Contracts;

/// <summary>
/// The operator's answer in the permission prompt. Owned by site permissions (P12).
/// Closing the prompt without an answer counts as Deny (H-02 R10).
/// </summary>
public enum PermissionChoice
{
    AllowSession,
    AllowDays25,
    Deny,
}
