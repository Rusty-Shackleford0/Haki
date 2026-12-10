namespace Haki.Contracts;

/// <summary>
/// The outcome of checking one tool before launch. Owned by the tool fingerprint (P6),
/// read by the tool launcher (P7) and shown on the Settings page.
/// </summary>
/// <param name="Outcome">Matched, Mismatched or Missing.</param>
/// <param name="Computed">The fingerprint Haki computed, or null when files were missing.</param>
/// <param name="Reason">Plain words for the tool message when the outcome is not Matched; empty when it is.</param>
public sealed record FingerprintResult(FingerprintResult.State Outcome, string? Computed, string Reason)
{
    /// <summary>What the check found. Nested because only this result uses it.</summary>
    public enum State
    {
        Matched,
        Mismatched,
        Missing,
    }
}
