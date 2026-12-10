namespace Haki.Contracts;

/// <summary>
/// The two kinds of file Haki reads from a drop folder, and nothing else (D6-01 6.2, H-02 R22 amended).
/// Owned by the drop folder reader (P30).
/// </summary>
public enum FoundFileKind
{
    /// <summary>A "&lt;name&gt;.haki-tool.json" registration file.</summary>
    Registration,

    /// <summary>A "&lt;name&gt;.haki-remove.json" removal note written by the Uninstaller.</summary>
    RemovalNote,
}
