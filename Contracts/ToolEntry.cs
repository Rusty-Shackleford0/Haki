using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// One Haki Powered tool as listed in haki-tools.json, or registered by import (Drop 3). Owned by the
/// tool manifest (P5), shared with the tool registry (P26), the tool fingerprint (P6) and the tool launcher (P7).
/// The Drop 3 fields carry defaults, so a manifest entry without them reads as before.
/// </summary>
/// <param name="Name">Name shown in the Haki Powered menu, for example "Scanner Whacker ++".</param>
/// <param name="RootFolder">The tool's working folder on this machine. A root set in Settings overrides it (HakiSettings.ToolRoots).</param>
/// <param name="ProgramPath">The program to start, relative to the root, for example "shell\publish\ScannerWhacker.exe".</param>
/// <param name="ToolFolders">Folders relative to the root whose files make up the fingerprint, for example "shell/publish".</param>
/// <param name="Fingerprint">The reference fingerprint, 64 hex characters, computed by the operator. Compared without regard to case.</param>
/// <param name="Version">The tool's version text, shown on its card; empty for a manifest entry (Drop 3).</param>
/// <param name="IconPath">The tool's .ico, relative to the root, or null for none (Drop 3).</param>
/// <param name="Source">Manifest or Registered (Drop 3).</param>
public sealed record ToolEntry(
    string Name,
    string RootFolder,
    string ProgramPath,
    IReadOnlyList<string> ToolFolders,
    string Fingerprint,
    string Version = "",
    string? IconPath = null,
    ToolSource Source = ToolSource.Manifest);
