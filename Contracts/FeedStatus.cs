using System;

namespace Haki.Contracts;

/// <summary>
/// The last fetch of one source, shown on the Feeds tab. Owned by the feed scheduler (P20).
/// </summary>
/// <param name="Source">The source's name.</param>
/// <param name="LastFetch">When it was last fetched, or null if not yet.</param>
/// <param name="Result">NotYet, Ok, Failed or Off.</param>
/// <param name="ItemCount">Items read on the last good fetch.</param>
/// <param name="Reason">Plain words when Result is Failed; empty otherwise.</param>
public sealed record FeedStatus(
    string Source,
    DateTimeOffset? LastFetch,
    FeedStatus.Outcome Result,
    int ItemCount,
    string Reason)
{
    /// <summary>What the last fetch did. Nested because only this status uses it.</summary>
    public enum Outcome
    {
        NotYet,
        Ok,
        Failed,
        Off,
    }
}
