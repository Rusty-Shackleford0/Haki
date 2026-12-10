namespace Haki.Contracts;

/// <summary>
/// One row of the package card's check list (D7-01 3.2). Owned by the package reader (P19), shared with the package
/// runner (P21), the bridge (P13) and the Tour page (P14).
/// </summary>
/// <param name="Check">Which check.</param>
/// <param name="State">Passed, failed, not run or running.</param>
/// <param name="Problem">Why it failed, in the tool message form; null unless Failed.</param>
/// <param name="Detail">A value the check found, shown beside the row, for example the computed fingerprint or "1834 entries"; null when none.</param>
public sealed record PackageCheckResult(PackageCheck Check, PackageCheckState State, ToolMessage? Problem, string? Detail);
