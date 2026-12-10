namespace Haki.Contracts;

/// <summary>What a DINKTv card shows (D8-01 4.2). Owned by the DINKTv catalog (P37), shared with the DINKTv page (P39).</summary>
public enum DinkTvCardKind
{
    /// <summary>The video library: the files in Haki Desktop\Dink TV, one playing at a time in the page's player (P38).</summary>
    Videos,

    /// <summary>An image with its caption, for example the TBC card.</summary>
    Image,
}
