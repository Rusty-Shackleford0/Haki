using System;

namespace Haki.Contracts;

/// <summary>
/// One file in Haki Desktop\Dink TV as the Videos card lists it: name, size and date (D8-01 4.2, open item 5). Owned by
/// the DINKTv video library (P38), shared with the Haki bridge (P14) and the DINKTv page (P39). Haki only reads the
/// folder; it never moves, renames or deletes a file there (D8R7).
/// </summary>
/// <param name="Name">The file's name, no folder.</param>
/// <param name="SizeBytes">The file's size on disk.</param>
/// <param name="ModifiedAt">When the file was last written.</param>
/// <param name="Playable">True for MP4 and WebM, the kinds the page's player is counted on to play.</param>
/// <param name="Address">The file's address under https://dinktv.local/videos/, read only and streamed; null when not playable.</param>
/// <param name="Reason">Why the file is not playable, for example an Ogg Theora file; null when playable.</param>
public sealed record DinkTvVideo(string Name, long SizeBytes, DateTimeOffset ModifiedAt, bool Playable, string? Address, string? Reason);
