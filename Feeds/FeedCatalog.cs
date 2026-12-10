using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Haki.Contracts;
using Haki.Settings;

namespace Haki.Feeds;

/// <summary>
/// Reads haki-feeds.json and keeps the feed sources. Process P17. Haki only reads the file; the operator edits it.
/// A host entry with a leading dot, ".example.com", matches example.com and every name under it.
/// </summary>
public sealed class FeedCatalog
{
    /// <summary>The sources that passed every check, in file order.</summary>
    public IReadOnlyList<FeedSource> Sources { get; private set; } = Array.Empty<FeedSource>();

    /// <summary>Loads the file. A bad entry is left out with a tool message; the rest load.</summary>
    public IReadOnlyList<ToolMessage> Load(string path)
    {
        var problems = new List<ToolMessage>();
        if (!File.Exists(path))
        {
            Sources = Array.Empty<FeedSource>();
            problems.Add(new ToolMessage("Feeds", "no sources", $"{Path.GetFileName(path)} is not beside Haki.", "Put haki-feeds.json in the Haki folder and start Haki again."));
            return problems;
        }

        CatalogFile? file;
        try
        {
            file = JsonSerializer.Deserialize<CatalogFile>(File.ReadAllText(path), SettingsStore.Json);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Sources = Array.Empty<FeedSource>();
            problems.Add(new ToolMessage("Feeds", "no sources", $"The source list could not be read ({ex.Message}).", "Fix haki-feeds.json and start Haki again."));
            return problems;
        }

        var kept = new List<FeedSource>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (FeedSource? source in file?.Sources ?? Array.Empty<FeedSource?>())
        {
            string? reason = source is null ? "The entry is empty." : Problem(source, names);
            if (reason is null && source is not null)
            {
                kept.Add(source);
                names.Add(source.Name);
            }
            else
            {
                problems.Add(new ToolMessage(
                    source?.Name is { Length: > 0 } name ? name : "A feed source",
                    "left out",
                    reason ?? "The entry is empty.",
                    "Fix the entry in haki-feeds.json and start Haki again."));
            }
        }

        Sources = kept;
        return problems;
    }

    /// <summary>The source with this name, or null.</summary>
    public FeedSource? Find(string name)
    {
        return Sources.FirstOrDefault(source => source.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True when the host is on the list: an exact name, or under a ".domain" entry.</summary>
    public static bool HostAllowed(string host, IReadOnlyList<string>? allowed)
    {
        if (allowed is null || string.IsNullOrEmpty(host))
        {
            return false;
        }

        string name = host.TrimEnd('.').ToLowerInvariant();
        foreach (string entry in allowed)
        {
            string rule = entry.Trim().ToLowerInvariant();
            if (rule.StartsWith('.'))
            {
                if (name == rule[1..] || name.EndsWith(rule, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            else if (name == rule)
            {
                return true;
            }
        }

        return false;
    }

    private static string? Problem(FeedSource source, HashSet<string> namesSoFar)
    {
        if (string.IsNullOrWhiteSpace(source.Name))
        {
            return "The entry has no name.";
        }

        if (namesSoFar.Contains(source.Name))
        {
            return "Another entry has the same name.";
        }

        if (!Enum.IsDefined(source.Category) || !Enum.IsDefined(source.Kind))
        {
            return "category or kind is not one Haki knows.";
        }

        if (source.Hosts is null || source.Hosts.Count == 0)
        {
            return "hosts must list at least one host.";
        }

        if (!Uri.TryCreate(source.Address, UriKind.Absolute, out Uri? address) || address.Scheme != Uri.UriSchemeHttps)
        {
            return "address must be a full https address.";
        }

        return HostAllowed(address.Host, source.Hosts) ? null : "The address's host is not in its hosts list.";
    }

    /// <summary>The file's outer shape: { "sources": [ entries ] }. Nested because only the catalog reads it.</summary>
    private sealed record CatalogFile(IReadOnlyList<FeedSource?>? Sources);
}
