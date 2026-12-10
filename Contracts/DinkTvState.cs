using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// What the DINKTv page draws (D8-01 4). Owned by the DINKTv video library (P38), with the cards from the DINKTv
/// catalog (P37); sent by the Haki bridge (P14) in the page state. Everything in it comes from this machine (D8R8).
/// </summary>
/// <param name="Folder">Full path of Haki Desktop\Dink TV (flat, operator 04:58), or null when Haki runs from no Haki Desktop found by place.</param>
/// <param name="Cards">The cards from dinktv.json, in file order.</param>
/// <param name="Videos">The files in the folder, by name, at most 500 (open item 5).</param>
/// <param name="FileCount">Every file in the folder, so the page can say how many were left off past 500.</param>
/// <param name="HeaderAddress">The page header art's address, or null when dinktv.json names none or the file is not there.</param>
/// <param name="AltBackgroundAddress">The hidden Alt+= background's address (operator 05:03), or null when none.</param>
/// <param name="Problems">Why the folder or dinktv.json could not be read in full, in the tool message form; empty when none.</param>
public sealed record DinkTvState(
    string? Folder,
    IReadOnlyList<DinkTvCard> Cards,
    IReadOnlyList<DinkTvVideo> Videos,
    int FileCount,
    string? HeaderAddress,
    string? AltBackgroundAddress,
    IReadOnlyList<ToolMessage> Problems);
