using System;

namespace Haki.Contracts;

/// <summary>
/// One tile open in the reading history: source, category and time only, never the page address or title
/// (H-02 R20). Owned by reading history (P23).
/// </summary>
/// <param name="Source">The source's name.</param>
/// <param name="Category">The tile category.</param>
/// <param name="OpenedAt">When the tile was opened; the entry goes 25 days after this.</param>
public sealed record HistoryEntry(string Source, TileCategory Category, DateTimeOffset OpenedAt);
