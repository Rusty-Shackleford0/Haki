using System;
using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// What C# sends a Haki page (landing, Settings or the tool page) so it can draw itself. Owned by the Haki bridge (P14).
/// Sent only to the haki.local host, never to the browse view. The Drop 2, Drop 3, 1.1 and 1.2 fields carry defaults.
/// </summary>
/// <param name="Settings">The current settings.</param>
/// <param name="Tools">The Haki Powered tools: from Drop 3 the merged list from the tool registry (P26), in display name order.</param>
/// <param name="Checks">The last fingerprint result per tool name; a tool not yet checked has no entry.</param>
/// <param name="BlockedCount">Requests the blocklists have refused since Haki started.</param>
/// <param name="Messages">Tool messages raised since the last state was sent, for the Activity log.</param>
/// <param name="Tiles">The tiles to show now, in order (Drop 2).</param>
/// <param name="Feeds">Every source's last fetch, for the Feeds tab (Drop 2).</param>
/// <param name="ThumbCacheBytes">Size of the thumbnail cache (Drop 2).</param>
/// <param name="ThumbOldest">When the oldest cached thumbnail was fetched, or null when the cache is empty (Drop 2).</param>
/// <param name="Stage">The learned weight stage now (Drop 2).</param>
/// <param name="Weights">Each category's weight now, on the stage's scale (Drop 2).</param>
/// <param name="Push">The push toward a skipped category, or null (Drop 2).</param>
/// <param name="Cards">One card per tool for the tool page, in display name order (Drop 3).</param>
/// <param name="Imports">The reports for the registration files being imported now, or null when no import is open (Drop 3).</param>
/// <param name="Addons">The addon list on the Haki Powered tab: every tool, found file and Haki Suite, in display name order (1.1).</param>
/// <param name="Patches">The patch cards under the drop zone, or null when none is open (1.1).</param>
/// <param name="Notes">The removal note cards not set aside, or null when there are none (1.1).</param>
/// <param name="DropFoldersInUse">The drop folders read last, full paths, for Settings (1.1).</param>
/// <param name="LastReadAt">When the drop folders were last read, or null (1.1).</param>
/// <param name="Package">The package card under the drop zone, or null when no package is dropped or chosen (1.2, D8-01 2).</param>
/// <param name="PackageRun">The run card of the current or last package Apply, or null before the first (1.2).</param>
/// <param name="DinkTv">The DINKTv page's cards and videos, or null until the page asks with ReadDinkTv (1.2, D8-01 4).</param>
public sealed record HakiPageState(
    HakiSettings Settings,
    IReadOnlyList<ToolEntry> Tools,
    IReadOnlyDictionary<string, FingerprintResult> Checks,
    long BlockedCount,
    IReadOnlyList<ToolMessage> Messages,
    IReadOnlyList<Tile>? Tiles = null,
    IReadOnlyList<FeedStatus>? Feeds = null,
    long ThumbCacheBytes = 0,
    DateTimeOffset? ThumbOldest = null,
    WeightStage Stage = WeightStage.Fixed,
    IReadOnlyList<CategoryWeight>? Weights = null,
    CategoryPush? Push = null,
    IReadOnlyList<ToolCard>? Cards = null,
    IReadOnlyList<ToolImportReport>? Imports = null,
    IReadOnlyList<AddonRow>? Addons = null,
    IReadOnlyList<PatchCard>? Patches = null,
    IReadOnlyList<NoteCard>? Notes = null,
    IReadOnlyList<string>? DropFoldersInUse = null,
    DateTimeOffset? LastReadAt = null,
    PackageCard? Package = null,
    PackageRun? PackageRun = null,
    DinkTvState? DinkTv = null);
