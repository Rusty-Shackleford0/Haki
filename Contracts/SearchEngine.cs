namespace Haki.Contracts;

/// <summary>
/// The search engines Haki can send a query to. Owned by the search router (P4),
/// which holds each engine's search address.
/// </summary>
public enum SearchEngine
{
    Brave,
    DuckDuckGo,
    Mojeek,
}
