namespace Haki.Contracts;

/// <summary>
/// How often feeds are fetched after the fetch at start (H-01 9.2). Owned by the feed scheduler (P20), shared with
/// the settings store (P3). StartOnly is preselected on first start setup.
/// </summary>
public enum FeedTempo
{
    StartOnly,
    Minutes15,
    Minutes30,
    Hour1,
    Hours3,
    Hours6,
}
