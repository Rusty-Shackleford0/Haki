using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Haki.Contracts;
using Haki.Settings;

namespace Haki.Feeds;

/// <summary>
/// Keeps feed items 14 days old or less in %LOCALAPPDATA%\Haki\feed-items.json, one per link. Process P21.
/// </summary>
public sealed class FeedItemStore
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(14);

    private readonly string _path;
    private List<FeedItem> _items = new();

    public FeedItemStore(string path)
    {
        _path = path;
    }

    /// <summary>Every kept item.</summary>
    public IReadOnlyList<FeedItem> Items => _items;

    /// <summary>Loads the file. A missing file is an empty store; a file that cannot be read is replaced at the next save.</summary>
    public ToolMessage? Load(DateTimeOffset now)
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        try
        {
            _items = JsonSerializer.Deserialize<List<FeedItem>>(File.ReadAllText(_path), SettingsStore.Json) ?? new List<FeedItem>();
            Prune(now);
            return null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _items = new List<FeedItem>();
            return new ToolMessage("Feed items", "started empty", $"feed-items.json could not be read ({ex.Message}).", "Nothing to do; the next fetch fills it.");
        }
    }

    /// <summary>Puts a source's fresh items in, keeping its older items that are still in date. Fresh wins on the same link.</summary>
    public void Replace(string source, IReadOnlyList<FeedItem> fresh, DateTimeOffset now)
    {
        var freshIds = new HashSet<string>(fresh.Select(item => item.Id), StringComparer.Ordinal);
        _items = _items
            .Where(item => !(item.Source.Equals(source, StringComparison.OrdinalIgnoreCase) && freshIds.Contains(item.Id)))
            .Concat(fresh)
            .ToList();
        Prune(now);
    }

    /// <summary>Drops items whose source is no longer in the catalog.</summary>
    public void Keep(IEnumerable<string> sourceNames)
    {
        var names = new HashSet<string>(sourceNames, StringComparer.OrdinalIgnoreCase);
        _items.RemoveAll(item => !names.Contains(item.Source));
    }

    /// <summary>Drops items older than 14 days.</summary>
    public void Prune(DateTimeOffset now)
    {
        _items.RemoveAll(item => item.Published < now - KeepFor);
    }

    /// <summary>The item with this id, or null.</summary>
    public FeedItem? Find(string id)
    {
        return _items.FirstOrDefault(item => item.Id == id);
    }

    /// <summary>Writes the file through a temporary file, so a failed write never leaves half a file.</summary>
    public ToolMessage? Save()
    {
        string temp = _path + ".tmp";
        try
        {
            string? folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllText(temp, JsonSerializer.Serialize(_items, SettingsStore.Json));
            File.Move(temp, _path, true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ToolMessage("Feed items", "not saved", $"feed-items.json could not be written ({ex.Message}).", "Nothing to do; Haki tries again after the next fetch.");
        }
    }
}
