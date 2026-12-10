using System;

namespace Haki.Contracts;

/// <summary>
/// One tile on the landing page. Owned by the tile ranker (P22), shared with the Haki bridge (P14) and the landing
/// page (P15). Text only; the thumbnail, if any, is the cached copy on https://thumbs.haki.local (H-02 R18).
/// </summary>
/// <param name="ItemId">The feed item's id, sent back in OpenTile.</param>
/// <param name="Title">Plain text title.</param>
/// <param name="Source">The source's name.</param>
/// <param name="Category">The tile category.</param>
/// <param name="Link">The https address it opens in the browse view.</param>
/// <param name="Thumbnail">The cached thumbnail's address on thumbs.haki.local, or null.</param>
/// <param name="Published">When it was published.</param>
public sealed record Tile(
    string ItemId,
    string Title,
    string Source,
    TileCategory Category,
    string Link,
    string? Thumbnail,
    DateTimeOffset Published);
