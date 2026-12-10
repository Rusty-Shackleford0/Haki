namespace Haki.Contracts;

/// <summary>
/// Every unmet fix of one payload item, in chain order, as one block to paste (D5-01 3b.4). Owned by the pre-flight checker (P16),
/// which writes the text from its own fixed forms (D5-02 DR11), shared with the bridge (P13), which opens PowerShell for it only
/// when it matches a block of the last run, and the Tour page (P14), which shows Copy all steps on a card with more than one fix.
/// Declared at Contracts phase open (operator 19:35).
/// </summary>
/// <param name="Item">The payload item's display name, as in PayloadItem.Name.</param>
/// <param name="Text">The fix commands, one per line, in the order of D5-01 3b.2.</param>
/// <param name="NeedsAdmin">True when any command in the block needs administrator rights; the card says so before the button is pressed (D5-02 DR8).</param>
public sealed record CopyAllSteps(string Item, string Text, bool NeedsAdmin);
