using System;
using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// Everything Haki keeps in %LOCALAPPDATA%\Haki\haki-settings.json. Owned by the settings store (P3),
/// shared with the main window (P2), the search router (P4), the blocklist filter (P11), site permissions (P12),
/// and from Drop 2 the feed scheduler (P20) and the tile ranker (P22), and from 1.1 the drop folder reader (P30), the tool registry (P26)
/// and the removal notes (P31). The Drop 2 fields carry defaults, so a
/// Drop 1 settings file still loads; the settings store fills any that are null. The 1.1 fields (D6-02 section 4)
/// carry defaults too, and a page save that leaves them null keeps the values already held.
/// </summary>
/// <param name="FirstStartDone">False until Settings has been saved once; while false, Haki opens Settings on start.</param>
/// <param name="EnginesOn">Search engines switched on. Never empty.</param>
/// <param name="DefaultEngine">The engine preselected on the landing page. Always one of EnginesOn.</param>
/// <param name="ToolRoots">Root folder per tool name set in Settings, overriding the manifest root. A tool with no entry uses the manifest root.</param>
/// <param name="BlockCategoriesOn">Blocklist categories switched on.</param>
/// <param name="DevToolsOn">DevTools on the browse view. Haki's own pages never have DevTools.</param>
/// <param name="KeptPermissions">Site permissions allowed for 25 days. Session allows are never written here.</param>
/// <param name="TileCount">Tiles on the landing page, 2 to 16; 7 preselected on first start setup.</param>
/// <param name="Tempo">How often feeds are fetched after the fetch at start.</param>
/// <param name="CategoryWeights">The operator's stage 1 weights, 1 to 10 per category; null means 5 each.</param>
/// <param name="SourcesOff">Names of sources switched off on the Feeds tab; null means none.</param>
/// <param name="PushDismissedUntil">Per category, the time a dismissed push may show again; null means none dismissed.</param>
/// <param name="DropFolders">The drop folders, full paths, as the operator set them in Settings; null means the ones found by place (D6-01 6.2) (1.1).</param>
/// <param name="ToolsOff">Names of tools with Enabled off; null means none (1.1).</param>
/// <param name="NotesSetAside">Removal notes set aside so they do not show again; null means none (1.1).</param>
public sealed record HakiSettings(
    bool FirstStartDone,
    IReadOnlyList<SearchEngine> EnginesOn,
    SearchEngine DefaultEngine,
    IReadOnlyDictionary<string, string> ToolRoots,
    IReadOnlyList<BlockCategory> BlockCategoriesOn,
    bool DevToolsOn,
    IReadOnlyList<PermissionGrant> KeptPermissions,
    int TileCount = 7,
    FeedTempo Tempo = FeedTempo.StartOnly,
    IReadOnlyDictionary<TileCategory, int>? CategoryWeights = null,
    IReadOnlyList<string>? SourcesOff = null,
    IReadOnlyDictionary<TileCategory, DateTimeOffset>? PushDismissedUntil = null,
    IReadOnlyList<string>? DropFolders = null,
    IReadOnlyList<string>? ToolsOff = null,
    IReadOnlyList<SetAsideNote>? NotesSetAside = null);
