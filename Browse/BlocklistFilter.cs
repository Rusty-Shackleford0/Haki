using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Haki.Contracts;

namespace Haki.Browse;

/// <summary>
/// Loads the shipped blocklists and says whether a host is on a list that is switched on. Process P11
/// (H-02 R8, R9, R14). A host is blocked when it, or any name it sits under, is on a list:
/// "ads.example.com" is blocked by "example.com".
/// </summary>
public sealed class BlocklistFilter
{
    /// <summary>Content lists are checked first, so a block names the most specific reason.</summary>
    private static readonly BlockCategory[] CheckOrder =
    {
        BlockCategory.Malware,
        BlockCategory.Adult,
        BlockCategory.Gambling,
        BlockCategory.Trackers,
    };

    private readonly Dictionary<BlockCategory, HashSet<string>> _lists = new();
    private HashSet<BlockCategory> _on = new();
    private long _blocked;

    /// <summary>Requests refused since Haki started.</summary>
    public long BlockedCount => Interlocked.Read(ref _blocked);

    /// <summary>
    /// Reads trackers.txt, adult.txt, malware.txt and gambling.txt from the folder. One host per line;
    /// "#" starts a comment; a hosts file line ("0.0.0.0 example.com") also works. A missing list loads
    /// empty with a tool message.
    /// </summary>
    public IReadOnlyList<ToolMessage> Load(string folder)
    {
        var problems = new List<ToolMessage>();
        foreach (BlockCategory category in CheckOrder)
        {
            string file = Path.Combine(folder, category.ToString().ToLowerInvariant() + ".txt");
            var hosts = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (string line in File.ReadLines(file))
                {
                    string? host = HostOf(line);
                    if (host is not null)
                    {
                        hosts.Add(host);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add(new ToolMessage(
                    $"{category} blocklist",
                    "empty",
                    $"{Path.GetFileName(file)} could not be read ({ex.Message}).",
                    "Put the file back in the Blocklists folder and start Haki again."));
            }

            _lists[category] = hosts;
        }

        return problems;
    }

    /// <summary>Takes the categories that are switched on from the settings.</summary>
    public void Apply(HakiSettings settings)
    {
        _on = new HashSet<BlockCategory>(settings.BlockCategoriesOn);
    }

    /// <summary>The category that blocks this address, or null when none does.</summary>
    public BlockCategory? Match(Uri address)
    {
        string host = address.DnsSafeHost.TrimEnd('.').ToLowerInvariant();
        if (host.Length == 0)
        {
            return null;
        }

        foreach (BlockCategory category in CheckOrder)
        {
            if (!_on.Contains(category) || !_lists.TryGetValue(category, out HashSet<string>? hosts) || hosts.Count == 0)
            {
                continue;
            }

            string name = host;
            while (true)
            {
                if (hosts.Contains(name))
                {
                    return category;
                }

                int dot = name.IndexOf('.');
                if (dot < 0)
                {
                    break;
                }

                name = name[(dot + 1)..];
            }
        }

        return null;
    }

    /// <summary>Counts one refused request.</summary>
    public void Count()
    {
        Interlocked.Increment(ref _blocked);
    }

    private static string? HostOf(string line)
    {
        int hash = line.IndexOf('#');
        string text = (hash >= 0 ? line[..hash] : line).Trim();
        if (text.Length == 0)
        {
            return null;
        }

        string host = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Last()
            .TrimStart('*')
            .Trim('.')
            .ToLowerInvariant();
        bool usable = host.Length > 0 && host.Contains('.') && !host.Contains('/') && !host.Contains(':');
        return usable ? host : null;
    }
}
