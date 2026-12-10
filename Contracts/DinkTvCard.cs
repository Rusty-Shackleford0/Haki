namespace Haki.Contracts;

/// <summary>
/// One card from DinkTV\dinktv.json, in file order (D8-01 4.2). Owned by the DINKTv catalog (P37), shared with the
/// main window (P2), whose DINKTv drop down lists the cards by title, and the DINKTv page (P39). A new card is a
/// dinktv.json entry and an image, with no code change.
/// </summary>
/// <param name="Id">The card's id from dinktv.json: letters, digits and hyphens. The drop down opens the page at this card.</param>
/// <param name="Title">The card's title, on the card and in the drop down.</param>
/// <param name="Kind">Videos or Image.</param>
/// <param name="ImageAddress">The card image's address on a Haki host, or null when the entry names none or the file is not there.</param>
/// <param name="Caption">The caption, shown exactly as written in dinktv.json; may be empty.</param>
public sealed record DinkTvCard(string Id, string Title, DinkTvCardKind Kind, string? ImageAddress, string Caption);
