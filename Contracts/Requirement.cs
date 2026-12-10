namespace Haki.Contracts;

/// <summary>
/// One need of one payload item, from the item's requires list in card-text.json, carried into payload.json
/// by make-payload.ps1 (D5-01 3a.1). Owned by the payload catalog (P3), shared with the pre-flight checker (P16).
/// </summary>
/// <param name="Check">Which check settles this need.</param>
/// <param name="Value">What the check looks for, when it takes one: the port number for PortFree, for example "47614"; the major version for DotNetDesktopRuntime, "9". Null for checks that take none.</param>
/// <param name="Level">How an unmet need is shown.</param>
public sealed record Requirement(PreflightCheck Check, string? Value, RequirementLevel Level);
