namespace Haki.Contracts;

/// <summary>What a payload item is. Owned by the payload catalog (P3).</summary>
public enum PayloadKind
{
    /// <summary>Haki, the browser. Installed in every start option and always first (I-02 IR1). Gets no registration file.</summary>
    Browser,

    /// <summary>A Haki Powered tool. Gets a registration file after it installs (I-02 IR7).</summary>
    Tool,

    /// <summary>
    /// The Haki Uninstaller (D5-01 3.2). Optional, offered only when its payload is present. Gets no Tour card,
    /// no fingerprint and no registration file; its shortcut reads Uninstall Haki Suite.
    /// </summary>
    Uninstaller,
}
