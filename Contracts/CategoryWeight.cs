namespace Haki.Contracts;

/// <summary>
/// One category's weight as the ranker uses it now, on the scale of the current stage. Owned by the tile ranker
/// (P22), shown on the Feeds tab.
/// </summary>
/// <param name="Category">The tile category.</param>
/// <param name="Weight">Its weight now: 1 to 10 in Fixed, 1 to 5 in Whittling, 0.05 to 1 in Super.</param>
public sealed record CategoryWeight(TileCategory Category, double Weight);
