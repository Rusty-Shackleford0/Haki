using System;
using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// One registration file, named "&lt;tool&gt;.haki-tool.json", written by the operator's run of
/// haki-fingerprint.ps1 -Register (H-01 11.2). Owned by the tool importer (P27), shared with the
/// tool registry (P26), which keeps the accepted ones in tools-registered.json. The later installer
/// client writes the same shape, so a tool installed on its own joins Haki the same way.
/// </summary>
/// <param name="Format">Always "haki-tool" (FormatName).</param>
/// <param name="FormatVersion">Always 1 (CurrentFormatVersion) in Drop 3.</param>
/// <param name="Name">The display name in Haki, 1 to 40 characters, no path characters, for example "Alarm Clock ++".</param>
/// <param name="Version">The tool's own version text, shown on its card; may be empty.</param>
/// <param name="RootFolder">Absolute path of the tool's working folder.</param>
/// <param name="ProgramPath">The exe, relative to the root, for example "shell\publish\AlarmClockPlusPlus.exe".</param>
/// <param name="ToolFolders">Folders relative to the root whose files make up the fingerprint (H-01 section 6).</param>
/// <param name="IconPath">The tool's .ico, relative to the root, or null for none.</param>
/// <param name="Fingerprint">The fingerprint from the operator's script run, 64 hex characters.</param>
/// <param name="FileCount">How many files the script hashed.</param>
/// <param name="MadeAt">When the script ran.</param>
public sealed record ToolRegistration(
    string Format,
    int FormatVersion,
    string Name,
    string Version,
    string RootFolder,
    string ProgramPath,
    IReadOnlyList<string> ToolFolders,
    string? IconPath,
    string Fingerprint,
    int FileCount,
    DateTimeOffset MadeAt)
{
    /// <summary>The value of Format in every registration file.</summary>
    public const string FormatName = "haki-tool";

    /// <summary>The only FormatVersion Drop 3 accepts.</summary>
    public const int CurrentFormatVersion = 1;
}
