namespace Haki.Contracts;

/// <summary>
/// What a registration file dropped on the patch drop zone is, against what Haki has registered
/// (D6-01 6.4). Owned by the tool importer (P27).
/// </summary>
public enum PatchKind
{
    /// <summary>No tool of that name is registered.</summary>
    NewTool,

    /// <summary>A tool of that name is registered with a different fingerprint.</summary>
    Patch,

    /// <summary>A tool of that name is registered with the same fingerprint.</summary>
    Same,
}
