using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// One source from haki-feeds.json, as it passed the Feed gate. Owned by the feed catalog (P17), shared with the
/// feed fetcher (P18) and the thumbnail cache (P24).
/// </summary>
/// <param name="Name">Name shown on tiles and on the Feeds tab, for example "Ars Technica". Unique.</param>
/// <param name="Category">The tile category its items fill.</param>
/// <param name="Kind">Feed or YouTube.</param>
/// <param name="Address">The full https feed address.</param>
/// <param name="Hosts">Hosts the feed fetch and its redirects may reach (H-02 R17).</param>
/// <param name="ImageHosts">Hosts its thumbnails may come from (H-02 R18). Empty means no thumbnails.</param>
public sealed record FeedSource(
    string Name,
    TileCategory Category,
    FeedKind Kind,
    string Address,
    IReadOnlyList<string> Hosts,
    IReadOnlyList<string> ImageHosts);
