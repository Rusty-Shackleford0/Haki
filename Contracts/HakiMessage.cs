using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// One message from a Haki page (landing, Settings or the tool page) to C#. Owned by the Haki bridge (P14),
/// which accepts it only from the haki.local host (H-02 R6). Fields not used by a kind stay null.
/// </summary>
/// <param name="Kind">What the page asks for.</param>
/// <param name="Query">Search: the words typed.</param>
/// <param name="Engine">Search: the engine picked on the switch.</param>
/// <param name="ToolName">LaunchTool, RemoveTool, UpdateTool and SetToolEnabled: the tool's display name.</param>
/// <param name="Settings">SaveSettings: the settings as edited on the page.</param>
/// <param name="Site">RemovePermission: the grant's site.</param>
/// <param name="Permission">RemovePermission: the grant's permission kind, by name.</param>
/// <param name="TileId">OpenTile: the tile's item id (Drop 2).</param>
/// <param name="Category">ShowCategory and DismissPush: the pushed category (Drop 2).</param>
/// <param name="FileName">CheckToolImport: the registration file's name (Drop 3).</param>
/// <param name="FileText">CheckToolImport: the registration file's text, at most 25 MB (Drop 3; 25 MB from 1.1, operator 00:53).</param>
/// <param name="Enabled">SetToolEnabled: the Enabled switch's new value (1.1).</param>
/// <param name="NoteKey">RemoveFromNote and KeepFromNote: the note card's Key as Haki sent it (1.1).</param>
/// <param name="DropFolders">SetDropFolders: the drop folders as edited in Settings, full paths (1.1).</param>
/// <param name="Files">DropFiles: the files dropped on the zone or picked with Choose files (1.1).</param>
/// <param name="PackageId">ApplyPackage and CancelPackage: the id of the package card shown; any other id is dropped and logged. A package path is never taken from the page (1.2).</param>
public sealed record HakiMessage(
    HakiMessageKind Kind,
    string? Query,
    SearchEngine? Engine,
    string? ToolName,
    HakiSettings? Settings,
    string? Site,
    string? Permission,
    string? TileId = null,
    TileCategory? Category = null,
    string? FileName = null,
    string? FileText = null,
    bool? Enabled = null,
    string? NoteKey = null,
    IReadOnlyList<string>? DropFolders = null,
    IReadOnlyList<DroppedFile>? Files = null,
    string? PackageId = null);
