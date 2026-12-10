namespace Haki.Contracts;

/// <summary>
/// The four tile categories (H-01 9.1). Owned by the feed catalog (P17), shared with the tile ranker (P22)
/// and reading history (P23). Memes is not a tile category; it is the Memes drop down (P25).
/// </summary>
public enum TileCategory
{
    Education,
    Tech,
    Learning,
    Humor,
}
