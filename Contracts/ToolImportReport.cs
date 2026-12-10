using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// What the tool importer found in one registration file, shown in the Settings Data card before
/// anything changes (H-01 11.2). Owned by the tool importer (P27), shared with the Haki bridge (P14)
/// and the Settings page (P16).
/// </summary>
/// <param name="FileName">The file the operator picked.</param>
/// <param name="Name">The tool's display name from the file, or null when the file could not be read.</param>
/// <param name="Checks">Every check, in the order run, each passed or failed with its reason.</param>
/// <param name="Computed">The fingerprint Haki computed, or null when the check did not get that far. Shown on a mismatch, never registered.</param>
/// <param name="Outcome">Ready, HeldBack, Imported or Cancelled.</param>
/// <param name="Reason">Plain words when the outcome is HeldBack; empty otherwise.</param>
/// <param name="ReplacesManifestEntry">True when a manifest entry has the same name and this registration will take its place.</param>
public sealed record ToolImportReport(
    string FileName,
    string? Name,
    IReadOnlyList<ToolImportReport.Check> Checks,
    string? Computed,
    ToolImportReport.State Outcome,
    string Reason,
    bool ReplacesManifestEntry)
{
    /// <summary>One check on the file. Nested because only this report uses it.</summary>
    /// <param name="What">The check, for example "program inside the root".</param>
    /// <param name="Passed">Whether it passed.</param>
    /// <param name="Reason">Plain words when it failed; empty when it passed.</param>
    public sealed record Check(string What, bool Passed, string Reason);

    /// <summary>Where the file stands. Nested because only this report uses it.</summary>
    public enum State
    {
        Ready,
        HeldBack,
        Imported,
        Cancelled,
    }
}
