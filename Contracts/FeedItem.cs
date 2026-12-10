using System;

namespace Haki.Contracts;

/// <summary>
/// One item read from a feed, as text only (H-02 R19). Owned by the feed reader (P19), shared with the feed item
/// store (P21) and the tile ranker (P22).
/// </summary>
/// <param name="Id">SHA-256 of the item's link, lower case hex; one item per link.</param>
/// <param name="Source">The source's name.</param>
/// <param name="Category">The source's tile category.</param>
/// <param name="Title">The title as plain text, markup removed.</param>
/// <param name="Link">The https address the tile opens in the browse view.</param>
/// <param name="Published">When the feed says it was published; the fetch time when the feed gives none.</param>
/// <param name="ThumbnailAddress">The image address the feed names, or null.</param>
public sealed record FeedItem(
    string Id,
    string Source,
    TileCategory Category,
    string Title,
    string Link,
    DateTimeOffset Published,
    string? ThumbnailAddress);
