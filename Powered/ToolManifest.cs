using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Haki.Contracts;
using Haki.Settings;

namespace Haki.Powered;

/// <summary>
/// Reads haki-tools.json and keeps the manifest's tools. Process P5.
/// Haki only reads the manifest; the operator edits it (H-02 section 4). From Drop 3 it hands its tools
/// to the tool registry (P26), which merges them with the registered ones, and its entry rules are
/// shared with the tool importer (P27) through EntryProblem.
/// </summary>
public sealed class ToolManifest
{
    /// <summary>The tools that passed every check, in manifest order.</summary>
    public IReadOnlyList<ToolEntry> Tools { get; private set; } = Array.Empty<ToolEntry>();

    /// <summary>
    /// Loads the manifest. Each entry that fails a check is left out with a tool message naming the reason;
    /// the rest load. A missing file gives an empty list and one message.
    /// </summary>
    public IReadOnlyList<ToolMessage> Load(string path)
    {
        var problems = new List<ToolMessage>();
        if (!File.Exists(path))
        {
            Tools = Array.Empty<ToolEntry>();
            problems.Add(new ToolMessage(
                "Haki Powered",
                "no tools",
                $"The tool list {Path.GetFileName(path)} is not beside Haki.",
                "Put haki-tools.json in the Haki folder and start Haki again."));
            return problems;
        }

        ManifestFile? file;
        try
        {
            file = JsonSerializer.Deserialize<ManifestFile>(File.ReadAllText(path), SettingsStore.Json);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Tools = Array.Empty<ToolEntry>();
            problems.Add(new ToolMessage(
                "Haki Powered",
                "no tools",
                $"The tool list could not be read ({ex.Message}).",
                "Fix haki-tools.json and start Haki again."));
            return problems;
        }

        var kept = new List<ToolEntry>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ToolEntry? entry in file?.Tools ?? Array.Empty<ToolEntry?>())
        {
            string? reason = entry is null
                ? "The entry is empty."
                : EntryProblem(entry) ?? (names.Contains(entry.Name) ? "Another entry has the same name." : null);
            if (reason is null && entry is not null)
            {
                kept.Add(entry with { Source = ToolSource.Manifest });
                names.Add(entry.Name);
            }
            else
            {
                problems.Add(new ToolMessage(
                    entry?.Name is { Length: > 0 } name ? name : "A Haki Powered entry",
                    "left out",
                    reason ?? "The entry is empty.",
                    "Fix the entry in haki-tools.json and start Haki again."));
            }
        }

        Tools = kept;
        return problems;
    }

    /// <summary>The tool with this name, or null.</summary>
    public ToolEntry? Find(string name)
    {
        return Tools.FirstOrDefault(tool => tool.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The root the tool runs from: the one set in Settings if any, otherwise the manifest root.</summary>
    public static string RootFor(ToolEntry tool, HakiSettings settings)
    {
        return settings.ToolRoots.TryGetValue(tool.Name, out string? root) && !string.IsNullOrWhiteSpace(root)
            ? root
            : tool.RootFolder;
    }

    /// <summary>
    /// Why an entry's name, root, program, folders or fingerprint cannot be used, or null when they can.
    /// Shared with the tool importer (P27) and the tool registry (P26). An empty fingerprint passes here
    /// (the manifest allows it until the operator computes one); the importer requires a full one.
    /// </summary>
    public static string? EntryProblem(ToolEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Name))
        {
            return "The entry has no name.";
        }

        if (string.IsNullOrWhiteSpace(entry.RootFolder) || !Path.IsPathFullyQualified(entry.RootFolder))
        {
            return "rootFolder must be a full path, for example C:\\Users\\JohnP\\Desktop\\Scanner Whacker ++.";
        }

        if (!IsInside(entry.ProgramPath))
        {
            return "programPath must be a path inside the root, with no \"..\" in it.";
        }

        if (entry.ToolFolders is null || entry.ToolFolders.Count == 0 || entry.ToolFolders.Any(folder => !IsInside(folder)))
        {
            return "toolFolders must list at least one folder inside the root, with no \"..\" in any.";
        }

        string program = Slashed(entry.ProgramPath);
        if (!entry.ToolFolders.Any(folder => program.StartsWith(Slashed(folder).TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)))
        {
            return "programPath must sit inside one of the toolFolders, so the fingerprint covers the program.";
        }

        bool fingerprintOk = string.IsNullOrEmpty(entry.Fingerprint)
            || (entry.Fingerprint.Length == 64 && entry.Fingerprint.All(Uri.IsHexDigit));
        return fingerprintOk ? null : "fingerprint must be 64 hex characters, or empty until the operator computes it.";
    }

    private static bool IsInside(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
        {
            return false;
        }

        return !Slashed(relative).Split('/').Any(part => part == "..");
    }

    private static string Slashed(string path)
    {
        return path.Replace('\\', '/');
    }

    /// <summary>The file's outer shape: { "tools": [ entries ] }. Nested because only the manifest reads it.</summary>
    private sealed record ManifestFile(IReadOnlyList<ToolEntry?>? Tools);
}
