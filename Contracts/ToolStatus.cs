namespace Haki.Contracts;

/// <summary>
/// The status shown on one row of the addon list (D6-01 6.1). Owned by the tool registry (P26), shared
/// with the Haki bridge (P14) and the Settings page (P16).
/// </summary>
public enum ToolStatus
{
    /// <summary>Registered or in the manifest, fingerprint not checked since Haki started.</summary>
    NotChecked,

    /// <summary>The fingerprint Haki computed matches.</summary>
    Matched,

    /// <summary>The fingerprint Haki computed differs.</summary>
    Mismatched,

    /// <summary>The program or a tool folder is not on this machine.</summary>
    Missing,

    /// <summary>Enabled is off: left out of the drop down and the tool page, still registered.</summary>
    Disabled,

    /// <summary>A registration file in a drop folder for a tool not registered yet. Found, not imported.</summary>
    Found,

    /// <summary>A registration file in a drop folder for a registered tool, with a different fingerprint.</summary>
    UpdateAvailable,

    /// <summary>A removal note from the Uninstaller names this tool. Haki removes nothing until the operator clicks.</summary>
    RemovedByUninstaller,

    /// <summary>Haki Suite itself, the browser, running now: no fingerprint check and no Enabled switch (1.1 Process files).</summary>
    Browser,
}
