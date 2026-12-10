using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// The card text a package carries, the same fields card-text.json gives a payload item (D7-01 2.1).
/// Part of the package manifest, owned by the package reader (P19), shared with the Tour page (P14).
/// </summary>
/// <param name="GlowWords">The short line spelled out on the card; null shows the name.</param>
/// <param name="Lines">Layman view: three to five plain lines on what it does.</param>
/// <param name="Needs">What it needs, one short phrase each, for example "WSL2".</param>
/// <param name="OperatorLines">Operator view: label and value pairs as "Label: value".</param>
public sealed record PackageCardText(
    string? GlowWords,
    IReadOnlyList<string>? Lines,
    IReadOnlyList<string>? Needs,
    IReadOnlyList<string>? OperatorLines);
