namespace Haki.Contracts;

/// <summary>
/// One registration file dropped on the patch drop zone (or picked with Choose files), opened as a card
/// under the zone (D6-01 6.4): new tool, patch or same, old and new side by side, and every H-01 11.2
/// check with its result. Apply imports the cards whose checks passed; a patch replaces the registered entry
/// and its fingerprint (R22), as Update does. Owned by the tool importer (P27), shared with the Haki bridge
/// (P14) and the Settings page (P16).
/// </summary>
/// <param name="Report">The checks and outcome, the same report Import all gives.</param>
/// <param name="Kind">NewTool, Patch or Same, or null when the file could not be read far enough to name the tool.</param>
/// <param name="IconPng">The tool's icon from the new file's iconPath, or null.</param>
/// <param name="OldVersion">The registered version, or null for a new tool.</param>
/// <param name="NewVersion">The version in the dropped file, or null when unread.</param>
/// <param name="OldFingerprint">The registered fingerprint, or null for a new tool.</param>
/// <param name="NewFingerprint">The fingerprint in the dropped file, or null when unread.</param>
public sealed record PatchCard(
    ToolImportReport Report,
    PatchKind? Kind,
    string? IconPng,
    string? OldVersion,
    string? NewVersion,
    string? OldFingerprint,
    string? NewFingerprint);
