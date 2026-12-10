namespace Haki.Contracts;

/// <summary>
/// The package checks of D7-01 3.1, in the order they run; the first that fails stops the rest. Owned by the package
/// reader (P19), shared with the package runner (P21), which runs them again at Apply, and the Tour page (P14).
/// </summary>
public enum PackageCheck
{
    /// <summary>The zip is at most 2 GB.</summary>
    Size,

    /// <summary>It opens as a zip; at most 20000 entries; at most 4 GB unpacked; no entry above 100 to 1.</summary>
    Zip,

    /// <summary>Every entry is haki-package.json or under tool/; no rooted path, drive, .., colon stream, device name or link; no two names differing only in case.</summary>
    Entries,

    /// <summary>The manifest reads as haki-package 1; name rule; every path inside tool/; the program an .exe in a tool folder; the icon an .ico of at most 1 MB.</summary>
    Manifest,

    /// <summary>The name is not Haki Suite 1.0 or Haki Uninstaller, and its folder is not one of theirs.</summary>
    Reserved,

    /// <summary>requires passes DR10; pre-flight runs each need; a not ready Block need holds Apply back.</summary>
    Needs,

    /// <summary>The fingerprint of the entries under the tool folders equals the manifest.</summary>
    Fingerprint,

    /// <summary>For an update the tool's program is not running; HakiUninstaller.exe is not running (L4). Haki may stay open.</summary>
    Guards,
}
