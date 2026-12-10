namespace Haki.Contracts;

/// <summary>
/// The learned weight stage, set by tile opens in the last 25 days (H-01 9.3). Owned by the tile ranker (P22).
/// Fixed: under 30 opens, the operator's weights 1 to 10. Whittling: 30 to 99, weights on 1 to 5 moved halfway
/// toward each category's share of opens. Super: 100 or more, each category's share of opens on 0 to 1, floor 0.05.
/// </summary>
public enum WeightStage
{
    Fixed,
    Whittling,
    Super,
}
