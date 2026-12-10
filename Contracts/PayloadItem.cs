using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// One item in Payload\payload.json, written by the operator's make-payload.ps1 run (I-01 section 8).
/// Owned by the payload catalog (P3), shared with the payload check (P4), the install planner (P6),
/// the unpacker (P8), the tool fingerprint (P9), the registration writer (P10), the pre-flight checker (P16) and the Tour page (P14).
/// </summary>
/// <param name="Name">Display name, as Haki shows it, for example "Quill ++" or "Haki Suite 1.0".</param>
/// <param name="Kind">Browser for Haki, Tool for a Haki Powered tool.</param>
/// <param name="Version">The item's own version text, shown on its card; may be empty.</param>
/// <param name="ZipFile">The payload zip's file name inside the Payload folder, no path.</param>
/// <param name="ZipSha256">SHA-256 of the zip, 64 hex characters, checked before it is opened (I-02 IR2).</param>
/// <param name="InstallFolder">Folder name under Haki Desktop\Programs, no path characters.</param>
/// <param name="ProgramPath">The exe, relative to the install folder.</param>
/// <param name="ProgramSha256">SHA-256 of the exe, used to check Haki before Open Haki Suite (I-02 IR6); may be empty for a tool.</param>
/// <param name="ToolFolders">Folders relative to the install folder that make up the fingerprint (H-01 section 6).</param>
/// <param name="IconPath">The item's .ico, relative to the install folder, or null for none.</param>
/// <param name="CardFront">Card art file name in wwwroot/cards, or null for none.</param>
/// <param name="CardBack">Second card art file name, or null when the card has one picture.</param>
/// <param name="GlowWords">The short line spelled out on the card, for example "A receive only radio scanner".</param>
/// <param name="Lines">Layman view: three to five plain lines on what it does.</param>
/// <param name="Needs">What it needs, one short phrase each, for example "WSL2".</param>
/// <param name="OperatorLines">Operator view: label and value pairs as "Label: value", for example "Backend: WSL2 Python, loopback only".</param>
/// <param name="Requires">What the item needs on this computer, from requires in card-text.json (D5-01 3a.1). Null in a payload.json made before 1.2; the catalog then reads it as .NET 9 and WebView2, which every item needs.</param>
public sealed record PayloadItem(
    string Name,
    PayloadKind Kind,
    string Version,
    string ZipFile,
    string ZipSha256,
    string InstallFolder,
    string ProgramPath,
    string ProgramSha256,
    IReadOnlyList<string> ToolFolders,
    string? IconPath,
    string? CardFront,
    string? CardBack,
    string GlowWords,
    IReadOnlyList<string> Lines,
    IReadOnlyList<string> Needs,
    IReadOnlyList<string> OperatorLines,
    IReadOnlyList<Requirement>? Requires = null);
