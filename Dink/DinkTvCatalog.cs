using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Haki.Contracts;
using Haki.Packages;
using Haki.Settings;

namespace Haki.Dink;

/// <summary>
/// Reads DinkTV\dinktv.json, published beside Haki.exe, for the DINKTv drop down and page. Process P37 (D8-01 4.1 to
/// 4.3). Haki only reads the file and the images it names; the operator writes them through the build, and a new card
/// is a dinktv.json entry and an image, with no code change. The images reach the page read only through the
/// dinktv-art.local host mapping of this folder. Every image path must stay inside the folder and be a PNG, JPG or WebP
/// of at most 5 MB (open item 7). A card that fails a check is left out with its reason; the rest load.
/// </summary>
public sealed class DinkTvCatalog
{
    /// <summary>The catalog's file name inside the DinkTV folder.</summary>
    public const string FileName = "dinktv.json";

    /// <summary>The host the DinkTV folder is mapped to, read only, for card art, header art and the Alt+= background.</summary>
    public const string ArtHost = "dinktv-art.local";

    /// <summary>The largest dinktv.json read.</summary>
    public const long MaxFileBytes = 1024 * 1024;

    /// <summary>The largest image a card may name (open item 7).</summary>
    public const long MaxImageBytes = 5L * 1024 * 1024;

    private static readonly string[] ImageEndings = { ".png", ".jpg", ".jpeg", ".webp" };

    private static readonly Regex IdRule = new("^[a-z0-9-]{1,40}$", RegexOptions.CultureInvariant);

    /// <param name="folder">Full path of the DinkTV folder beside Haki.exe.</param>
    public DinkTvCatalog(string folder)
    {
        Folder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
    }

    /// <summary>Full path of the DinkTV folder.</summary>
    public string Folder { get; }

    /// <summary>The cards that passed every check, in file order.</summary>
    public IReadOnlyList<DinkTvCard> Cards { get; private set; } = Array.Empty<DinkTvCard>();

    /// <summary>The page header art's address, or null.</summary>
    public string? HeaderAddress { get; private set; }

    /// <summary>The hidden Alt+= background's address (operator 05:03), or null.</summary>
    public string? AltBackgroundAddress { get; private set; }

    /// <summary>Reads the file again. Returns why anything was left out, in the tool message form; empty when nothing was.</summary>
    public IReadOnlyList<ToolMessage> Load()
    {
        var problems = new List<ToolMessage>();
        Cards = Array.Empty<DinkTvCard>();
        HeaderAddress = null;
        AltBackgroundAddress = null;
        string path = Path.Combine(Folder, FileName);
        if (!File.Exists(path))
        {
            problems.Add(new ToolMessage("DINKTv", "no cards", $"{FileName} is not in {Folder}.", "Put dinktv.json in the DinkTV folder and build Haki again."));
            return problems;
        }

        CatalogFile? file;
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes)
            {
                problems.Add(new ToolMessage("DINKTv", "no cards", $"{FileName} is larger than 1 MB.", "Shorten dinktv.json and build Haki again."));
                return problems;
            }

            file = JsonSerializer.Deserialize<CatalogFile>(File.ReadAllText(path), SettingsStore.Json);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            problems.Add(new ToolMessage("DINKTv", "no cards", $"{FileName} could not be read ({ex.Message}).", "Fix dinktv.json and build Haki again."));
            return problems;
        }

        HeaderAddress = AddressOf(file?.Header, "The header art", problems);
        AltBackgroundAddress = AddressOf(file?.AltBackground, "The Alt+= background", problems);

        var kept = new List<DinkTvCard>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (CardEntry? entry in file?.Cards ?? Array.Empty<CardEntry?>())
        {
            string what = entry?.Title is { Length: > 0 } title ? title : "A DINKTv card";
            string? problem = entry is null ? "The entry is empty."
                : entry.Id is null || !IdRule.IsMatch(entry.Id) ? "Its id must be 1 to 40 of a to z, 0 to 9 and dashes."
                : !ids.Add(entry.Id) ? $"Its id {entry.Id} is used twice."
                : string.IsNullOrWhiteSpace(entry.Title) || entry.Title.Length > 60 ? "Its title must be 1 to 60 characters."
                : entry.Kind is null || !Enum.IsDefined(entry.Kind.Value) ? "Its kind must be Videos or Image."
                : null;
            if (problem is not null)
            {
                problems.Add(new ToolMessage(what, "left out", problem, "Fix the entry in dinktv.json and build Haki again."));
                continue;
            }

            string? image = AddressOf(entry!.Image, $"The image of {what}", problems);
            kept.Add(new DinkTvCard(entry.Id!, entry.Title!, entry.Kind!.Value, image, entry.Caption ?? string.Empty));
        }

        Cards = kept;
        return problems;
    }

    /// <summary>The address of an image named in dinktv.json, or null with the reason added when it may not be shown.</summary>
    private string? AddressOf(string? relative, string what, List<ToolMessage> problems)
    {
        if (relative is null)
        {
            return null;
        }

        string? problem = null;
        string full = string.Empty;
        if (!PackageRules.IsSafeRelative(relative) || !ImageEndings.Any(e => relative.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
        {
            problem = $"{relative} must be a .png, .jpg or .webp inside the DinkTV folder.";
        }
        else
        {
            full = Path.GetFullPath(Path.Combine(Folder, relative));
            if (!full.StartsWith(Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                problem = $"{relative} is outside the DinkTV folder.";
            }
            else if (!File.Exists(full))
            {
                problem = $"{relative} is not in the DinkTV folder.";
            }
            else if (new FileInfo(full).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                problem = $"{relative} is a link to another place.";
            }
            else if (new FileInfo(full).Length > MaxImageBytes)
            {
                problem = $"{relative} is larger than 5 MB.";
            }
        }

        if (problem is not null)
        {
            problems.Add(new ToolMessage(what, "not shown", problem, "Fix dinktv.json or the image, then build Haki again."));
            return null;
        }

        string path = Path.GetRelativePath(Folder, full).Replace('\\', '/');
        return $"https://{ArtHost}/" + string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
    }

    /// <summary>The file's outer shape. Nested because only the catalog reads it.</summary>
    private sealed record CatalogFile(string? Header, string? AltBackground, IReadOnlyList<CardEntry?>? Cards);

    /// <summary>One card as dinktv.json writes it. Nested because only the catalog reads it.</summary>
    private sealed record CardEntry(string? Id, string? Title, DinkTvCardKind? Kind, string? Image, string? Caption);
}
