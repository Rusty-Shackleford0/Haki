using System;

namespace Haki.Contracts;

/// <summary>
/// One card on the tool page (H-01 11.3). Owned by the tool page (P29), shared with the Haki bridge (P14),
/// the tool registry (P26) and the tool icon reader (P28). The card art is the operator's; this is the data
/// fitted onto it. If his cards need more fields, this contract reopens at the Tool page phase.
/// </summary>
/// <param name="Name">The display name.</param>
/// <param name="Version">The tool's version text; may be empty.</param>
/// <param name="IconPng">The 64 px frame of the tool's own .ico as a "data:image/png;base64," address, or null to show Haki.ico dimmed.</param>
/// <param name="Status">NotChecked, Matched, Mismatched or Missing.</param>
/// <param name="Source">Manifest or Registered.</param>
/// <param name="LastChecked">When the fingerprint was last checked, or null if not yet.</param>
/// <param name="Reason">Plain words when the status is Mismatched or Missing; empty otherwise.</param>
public sealed record ToolCard(
    string Name,
    string Version,
    string? IconPng,
    ToolCard.State Status,
    ToolSource Source,
    DateTimeOffset? LastChecked,
    string Reason)
{
    /// <summary>The card's status. Nested because only this card uses it.</summary>
    public enum State
    {
        NotChecked,
        Matched,
        Mismatched,
        Missing,
    }
}
