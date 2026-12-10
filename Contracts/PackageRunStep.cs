namespace Haki.Contracts;

/// <summary>
/// One line of the package run card (D7-01 4.7). Owned by the package runner (P21), shared with the bridge (P13)
/// and the Tour page (P14). The same words go to install-log.txt.
/// </summary>
/// <param name="Kind">Which step.</param>
/// <param name="State">Where it stands.</param>
/// <param name="Detail">What it did, for example the archive name or the computed fingerprint; null when nothing to show.</param>
/// <param name="Problem">Why it failed, in the tool message form; null unless Failed.</param>
public sealed record PackageRunStep(PackageRunStepKind Kind, PackageRunStepState State, string? Detail, ToolMessage? Problem);
