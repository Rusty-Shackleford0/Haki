namespace Haki.Contracts;

/// <summary>
/// One numbered step of the fix for an unmet need (D5-01 3a.3). Owned by the pre-flight checker (P16), shared with the bridge (P13),
/// the PowerShell opener (P17) and the Tour page (P14), which shows a copy button beside each command.
/// Declared at Contracts phase open: the spec asks for numbered steps, each with its exact command.
/// </summary>
/// <param name="Text">The step in plain words, for example "Restart the computer when it finishes."</param>
/// <param name="Command">The exact command to type, for example "wsl --install"; null for a step with no command.</param>
public sealed record FixStep(string Text, string? Command);
