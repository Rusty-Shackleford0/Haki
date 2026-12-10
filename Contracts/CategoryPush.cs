namespace Haki.Contracts;

/// <summary>
/// The one push toward a skipped category shown above the tiles (H-01 9.3a). Owned by the tile ranker (P22),
/// shared with the Haki bridge (P14) and the landing page (P15).
/// </summary>
/// <param name="Category">The category being pushed.</param>
/// <param name="Reason">The line shown, for example "You have not opened Learning lately. Show some?".</param>
public sealed record CategoryPush(TileCategory Category, string Reason);
