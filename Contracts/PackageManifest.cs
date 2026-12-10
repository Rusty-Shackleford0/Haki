using System;
using System.Collections.Generic;

namespace Haki.Contracts;

/// <summary>
/// The manifest of a tool package, "haki-package.json" at the top of "&lt;name&gt; &lt;version&gt;.haki-package.zip",
/// format haki-package 1 (D7-01 2.1). Written by make-package.ps1 (P18), read and checked by the package reader (P19),
/// shared with the package unpacker (P20) and the package runner (P21). Read with web JSON defaults (camelCase names).
/// </summary>
/// <param name="Format">Always "haki-package" (FormatName).</param>
/// <param name="FormatVersion">Always 1 (CurrentFormatVersion).</param>
/// <param name="Name">The display name, by the H-01 11.2 name rule (1 to 40 characters, no path characters); also the folder under Haki Desktop\Programs.</param>
/// <param name="Version">The tool's own version text; may be empty.</param>
/// <param name="ProgramPath">The exe, relative to tool/, inside one of the tool folders.</param>
/// <param name="ToolFolders">Folders relative to tool/ whose files make the fingerprint (H-01 section 6).</param>
/// <param name="IconPath">An .ico relative to tool/, at most 1 MB, or null for none.</param>
/// <param name="Fingerprint">The fingerprint make-package.ps1 computed by the H-01 section 6 rule, 64 lower case hex characters.</param>
/// <param name="FileCount">How many files make-package.ps1 hashed for it.</param>
/// <param name="MadeAt">When the package was made, with its offset.</param>
/// <param name="Requires">The tool's needs, the D5-02 DR10 patterns, as card-text.json holds them; null or empty when it has none. Every package also gets .NET 9 and WebView2, as a payload item does.</param>
/// <param name="Card">The card text shown on the package card; null shows the name only.</param>
public sealed record PackageManifest(
    string Format,
    int FormatVersion,
    string Name,
    string Version,
    string ProgramPath,
    IReadOnlyList<string> ToolFolders,
    string? IconPath,
    string Fingerprint,
    int FileCount,
    DateTimeOffset MadeAt,
    IReadOnlyList<Requirement>? Requires,
    PackageCardText? Card)
{
    /// <summary>The value of Format in every manifest.</summary>
    public const string FormatName = "haki-package";

    /// <summary>The FormatVersion Installer 1.4 accepts.</summary>
    public const int CurrentFormatVersion = 1;

    /// <summary>The manifest's entry name at the top of the zip.</summary>
    public const string EntryName = "haki-package.json";

    /// <summary>Every other entry lives under this folder; it lands as Programs\&lt;name&gt;.</summary>
    public const string ToolPrefix = "tool/";

    /// <summary>The ending every package file name has.</summary>
    public const string FileEnding = ".haki-package.zip";
}
