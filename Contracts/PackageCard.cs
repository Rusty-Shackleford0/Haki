using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// The package card under the drop zone (D7-01 3.2): what the package is, what it would do, every check and the needs.
/// Kept in the installer page state only, never on disk (D7-02 section 4). Owned by the installer bridge (P13), built
/// from the package reader (P19), shared with the Tour page (P14).
/// </summary>
/// <param name="Id">A new id for every drop or choice; ApplyPackage and CancelPackage act only when they carry the card's own id.</param>
/// <param name="FileName">The zip's file name, no folder.</param>
/// <param name="FullPath">The zip's full path, from the drop or the file picker (P22); never from page text.</param>
/// <param name="SizeBytes">The zip's size on disk.</param>
/// <param name="Name">The manifest's name; null when the manifest was not read.</param>
/// <param name="Kind">New tool, update or same as installed; null when the checks stopped before it could be known.</param>
/// <param name="PackageVersion">The manifest's version; null when not read.</param>
/// <param name="PackageFingerprint">The manifest's fingerprint; null when not read.</param>
/// <param name="InstalledVersion">The version in Registrations\&lt;name&gt;.haki-tool.json, when there is one; null otherwise.</param>
/// <param name="InstalledFingerprint">The fingerprint of Programs\&lt;name&gt; on disk; null when it is not installed.</param>
/// <param name="IconData">The package icon as a data address for the card image; null when it has none.</param>
/// <param name="Card">The card text from the manifest; null shows the name only.</param>
/// <param name="Checks">Every check of D7-01 3.1, in order, with its result.</param>
/// <param name="Needs">One pre-flight row per need, from the package's own pre-flight run; null while it runs or when check 6 was not reached.</param>
/// <param name="CanApply">True only when every check passed, the kind is not same as installed, and no Block need is not ready.</param>
/// <param name="Problem">The first failure, or why Apply is not offered, in the tool message form; null when Apply is offered.</param>
public sealed record PackageCard(
    string Id,
    string FileName,
    string FullPath,
    long SizeBytes,
    string? Name,
    PackageKind? Kind,
    string? PackageVersion,
    string? PackageFingerprint,
    string? InstalledVersion,
    string? InstalledFingerprint,
    string? IconData,
    PackageCardText? Card,
    IReadOnlyList<PackageCheckResult> Checks,
    IReadOnlyList<PreflightResult>? Needs,
    bool CanApply,
    ToolMessage? Problem);
