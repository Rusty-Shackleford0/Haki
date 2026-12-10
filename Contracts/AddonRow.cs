using System;

namespace Haki.Contracts;

/// <summary>
/// One row of the addon list on the Haki Powered tab (D6-01 6.1): a registered or manifest tool, a found
/// registration not yet imported, or Haki Suite itself. Owned by the tool registry (P26), shared with the
/// Haki bridge (P14) and the Settings page (P16).
/// </summary>
/// <param name="Name">The display name.</param>
/// <param name="Version">The version text; may be empty.</param>
/// <param name="IconPng">The tool's own icon as a "data:image/png;base64," address, or null to show Haki.ico dimmed.</param>
/// <param name="Source">Manifest, Registered or Found.</param>
/// <param name="Status">What the row shows (ToolStatus).</param>
/// <param name="Enabled">The Enabled switch. Always true for Haki Suite and for a found row.</param>
/// <param name="CanSwitch">False for Haki Suite (the browser has no switch) and for a found row.</param>
/// <param name="CanRemove">True for a registered tool, which Remove takes off the list.</param>
/// <param name="FoundFile">For Found and UpdateAvailable: the drop folder file's full path; null otherwise.</param>
/// <param name="FoundVersion">For UpdateAvailable: the version in the found file; null otherwise.</param>
/// <param name="LastChecked">When the fingerprint was last checked, or null.</param>
/// <param name="Reason">Plain words for Mismatched, Missing or a held back found file; empty otherwise.</param>
public sealed record AddonRow(
    string Name,
    string Version,
    string? IconPng,
    ToolSource Source,
    ToolStatus Status,
    bool Enabled,
    bool CanSwitch,
    bool CanRemove,
    string? FoundFile,
    string? FoundVersion,
    DateTimeOffset? LastChecked,
    string Reason);
