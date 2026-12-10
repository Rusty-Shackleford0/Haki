namespace Haki.Contracts;

/// <summary>
/// One link in the Memes drop down, from haki-links.json (H-02 R21). Owned by the link menu (P25).
/// </summary>
/// <param name="Label">The label shown, for example "9gag".</param>
/// <param name="Address">The https address it opens in the browse view.</param>
public sealed record LinkEntry(string Label, string Address);
