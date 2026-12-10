using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Haki.Contracts;

namespace Haki.Settings;

/// <summary>
/// Loads and saves haki-settings.json and holds the settings Haki is running with. Process P3.
/// Every other process reads Current and listens to Changed; only this class writes the file.
/// </summary>
public sealed class SettingsStore
{
    /// <summary>The JSON shape shared by the settings file and the Haki pages: camel case names, enums by name.</summary>
    public static readonly JsonSerializerOptions Json = CreateJson();

    private readonly string _path;

    /// <param name="path">Full path of haki-settings.json, normally %LOCALAPPDATA%\Haki\haki-settings.json.</param>
    public SettingsStore(string path)
    {
        _path = path;
        Current = Defaults();
    }

    /// <summary>The settings Haki is running with.</summary>
    public HakiSettings Current { get; private set; }

    /// <summary>Raised after a successful save, with the settings as saved.</summary>
    public event Action<HakiSettings>? Changed;

    /// <summary>The settings on a first start: all three engines on with Brave as the default, trackers, adult and malware lists on.</summary>
    public static HakiSettings Defaults()
    {
        return new HakiSettings(
            FirstStartDone: false,
            EnginesOn: new[] { SearchEngine.Brave, SearchEngine.DuckDuckGo, SearchEngine.Mojeek },
            DefaultEngine: SearchEngine.Brave,
            ToolRoots: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            BlockCategoriesOn: new[] { BlockCategory.Trackers, BlockCategory.Adult, BlockCategory.Malware },
            DevToolsOn: false,
            KeptPermissions: Array.Empty<PermissionGrant>(),
            TileCount: 7,
            Tempo: FeedTempo.StartOnly,
            CategoryWeights: Enum.GetValues<TileCategory>().ToDictionary(category => category, _ => 5),
            SourcesOff: Array.Empty<string>(),
            PushDismissedUntil: new Dictionary<TileCategory, DateTimeOffset>(),
            DropFolders: null,
            ToolsOff: Array.Empty<string>(),
            NotesSetAside: Array.Empty<SetAsideNote>());
    }

    /// <summary>
    /// Reads the file. A missing file gives the defaults with no message. A file that cannot be read is kept
    /// beside it as haki-settings.bad.json, the defaults are used, and a tool message says so.
    /// </summary>
    public ToolMessage? Load()
    {
        if (!File.Exists(_path))
        {
            Current = Defaults();
            return null;
        }

        try
        {
            HakiSettings? read = JsonSerializer.Deserialize<HakiSettings>(File.ReadAllText(_path), Json);
            if (read is null)
            {
                throw new JsonException("The file holds no settings.");
            }

            Current = Clean(read);
            return null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            string badCopy = Path.ChangeExtension(_path, ".bad.json");
            string kept = TryKeepBadCopy(badCopy)
                ? $"The old file was kept as {Path.GetFileName(badCopy)}."
                : "The old file could not be kept.";
            Current = Defaults();
            return new ToolMessage(
                "Haki settings",
                "reset to defaults",
                $"The settings file could not be read ({ex.Message}). {kept}",
                "Open Settings and set Haki up again.");
        }
    }

    /// <summary>
    /// Cleans and writes the settings, then makes them Current and raises Changed. Written to a temporary
    /// file first and moved over the old one, so a failed write never leaves half a file.
    /// </summary>
    public ToolMessage? Save(HakiSettings next)
    {
        HakiSettings clean = Clean(next);
        string temp = _path + ".tmp";
        try
        {
            string? folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllText(temp, JsonSerializer.Serialize(clean, Json));
            File.Move(temp, _path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ToolMessage(
                "Haki settings",
                "not saved",
                $"The settings file could not be written ({ex.Message}).",
                "Check that the Haki folder in AppData\\Local can be written, then save again.");
        }

        Current = clean;
        Changed?.Invoke(clean);
        return null;
    }

    /// <summary>
    /// Fills any list the file left out, keeps the engines valid (SearchRouter.Normalize), and drops
    /// session grants, which are never written (H-02 R10). From Drop 2 it also keeps the tile count on 2 to 16,
    /// the stage 1 weights on 1 to 10 for every category, and fills the sources off and push dismissals.
    /// From 1.1: drop folders stay null (the ones found by place) or become full paths, each once; tools off and notes
    /// set aside lose empty and repeated entries.
    /// </summary>
    private static HakiSettings Clean(HakiSettings settings)
    {
        // Names differing only in case collapse to one entry, the last one read, instead of failing.
        var roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, string> pair in settings.ToolRoots ?? new Dictionary<string, string>())
        {
            if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
            {
                roots[pair.Key] = pair.Value;
            }
        }

        HakiSettings filled = settings with
        {
            EnginesOn = settings.EnginesOn ?? Array.Empty<SearchEngine>(),
            ToolRoots = roots,
            BlockCategoriesOn = (settings.BlockCategoriesOn ?? Array.Empty<BlockCategory>()).Distinct().ToArray(),
            KeptPermissions = (settings.KeptPermissions ?? Array.Empty<PermissionGrant>())
                .Where(grant => grant.Lasts == PermissionGrant.Span.Days25)
                .ToArray(),
            TileCount = Math.Clamp(settings.TileCount <= 0 ? 7 : settings.TileCount, 2, 16),
            Tempo = Enum.IsDefined(settings.Tempo) ? settings.Tempo : FeedTempo.StartOnly,
            CategoryWeights = Enum.GetValues<TileCategory>().ToDictionary(
                category => category,
                category => settings.CategoryWeights is not null && settings.CategoryWeights.TryGetValue(category, out int weight)
                    ? Math.Clamp(weight, 1, 10)
                    : 5),
            SourcesOff = (settings.SourcesOff ?? Array.Empty<string>())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            PushDismissedUntil = settings.PushDismissedUntil is null
                ? new Dictionary<TileCategory, DateTimeOffset>()
                : new Dictionary<TileCategory, DateTimeOffset>(settings.PushDismissedUntil),
            DropFolders = settings.DropFolders?
                .Where(folder => !string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder))
                .Select(folder => Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            ToolsOff = (settings.ToolsOff ?? Array.Empty<string>())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            NotesSetAside = (settings.NotesSetAside ?? Array.Empty<SetAsideNote>())
                .Where(note => note is not null && !string.IsNullOrWhiteSpace(note.Name))
                .GroupBy(note => (Name: note.Name.ToUpperInvariant(), note.RemovedAt))
                .Select(group => group.First())
                .ToArray(),
        };
        return SearchRouter.Normalize(filled);
    }

    private bool TryKeepBadCopy(string badCopy)
    {
        try
        {
            File.Copy(_path, badCopy, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
