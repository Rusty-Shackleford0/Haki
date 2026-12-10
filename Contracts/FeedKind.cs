namespace Haki.Contracts;

/// <summary>
/// How a source's feed is read. Owned by the feed catalog (P17). A YouTube feed is Atom with its thumbnail in
/// media:group; every other feed is RSS 2.0 or Atom.
/// </summary>
public enum FeedKind
{
    Feed,
    YouTube,
}
