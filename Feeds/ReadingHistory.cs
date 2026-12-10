using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Haki.Contracts;
using Haki.Settings;

namespace Haki.Feeds;

/// <summary>
/// The reading history in %LOCALAPPDATA%\Haki\history.json: source, category and time of each tile opened, never
/// the page address or title (H-02 R20). Each entry goes 25 days after it was made. Process P23.
/// </summary>
public sealed class ReadingHistory
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(25);

    private readonly string _path;
    private List<HistoryEntry> _entries = new();

    public ReadingHistory(string path)
    {
        _path = path;
    }

    /// <summary>Every kept entry, oldest first.</summary>
    public IReadOnlyList<HistoryEntry> Entries => _entries;

    public ToolMessage? Load(DateTimeOffset now)
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        try
        {
            _entries = JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(_path), SettingsStore.Json) ?? new List<HistoryEntry>();
            Prune(now);
            return null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _entries = new List<HistoryEntry>();
            return new ToolMessage("Reading history", "started empty", $"history.json could not be read ({ex.Message}).", "Nothing to do; weights start again at stage 1.");
        }
    }

    /// <summary>Records one tile open and saves.</summary>
    public ToolMessage? Record(string source, TileCategory category, DateTimeOffset now)
    {
        _entries.Add(new HistoryEntry(source, category, now));
        Prune(now);
        return Save();
    }

    /// <summary>Drops entries older than 25 days. Returns true when any went.</summary>
    public bool Prune(DateTimeOffset now)
    {
        return _entries.RemoveAll(entry => entry.OpenedAt < now - KeepFor) > 0;
    }

    /// <summary>Removes every entry and saves.</summary>
    public ToolMessage? Clear()
    {
        _entries.Clear();
        return Save();
    }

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

            File.WriteAllText(temp, JsonSerializer.Serialize(_entries, SettingsStore.Json));
            File.Move(temp, _path, true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ToolMessage("Reading history", "not saved", $"history.json could not be written ({ex.Message}).", "Check that the Haki folder in AppData\\Local can be written.");
        }
    }
}
