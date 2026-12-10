namespace Haki.Contracts;

/// <summary>
/// Where a Haki Powered tool's entry came from. Owned by the tool registry (P26).
/// A Registered entry replaces a Manifest entry with the same name (H-02 R22). From 1.1 the addon list also
/// shows Found: a registration file in a drop folder, not imported yet (D6-01 6.1). A ToolEntry is never Found.
/// </summary>
public enum ToolSource
{
    Manifest,
    Registered,
    Found,
}
