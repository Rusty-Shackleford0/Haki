using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// The result of one check for one payload item (D5-01 3a.2, 3b.2). Owned by the pre-flight checker (P16), shared with the bridge (P13),
/// the install runner (P12), the PowerShell opener (P17) and the Tour page (P14), which shows a row on the Pre-flight card
/// and the unmet needs on the item's own card.
/// </summary>
/// <param name="Item">The payload item's display name, as in PayloadItem.Name.</param>
/// <param name="Check">The check that ran.</param>
/// <param name="State">Ready, not ready, warning or waiting on.</param>
/// <param name="Reason">Why, in plain words, for example "Needs WSL2: not found on this computer". Null when ready, unless the row carries a note such as "held through WSL, most likely this tool's own backend".</param>
/// <param name="FixSteps">The fix as numbered steps; empty when ready, when waiting on, or when there is no fix to type, for example a dongle to plug in.</param>
/// <param name="NeedsAdmin">True when a fix step needs administrator rights; the card says so before the button is pressed (D5-02 DR8).</param>
/// <param name="Value">Which value the row is for, from the item's requires entry, for example "python3-venv", "3.12" or "pyrtlsdr==0.3.0"; null for a check that takes none (D5-03 1c).</param>
/// <param name="WaitingFor">The earlier check this row waits on when State is WaitingOn; null otherwise (D5-01 3b.2).</param>
public sealed record PreflightResult(
    string Item,
    PreflightCheck Check,
    PreflightState State,
    string? Reason,
    IReadOnlyList<FixStep> FixSteps,
    bool NeedsAdmin,
    string? Value = null,
    PreflightCheck? WaitingFor = null);
