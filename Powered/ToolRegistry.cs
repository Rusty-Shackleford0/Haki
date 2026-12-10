using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Haki.Contracts;
using Haki.Settings;

namespace Haki.Powered;

/// <summary>
/// The one Haki Powered list: the manifest's tools plus the registered ones, in display name order.
/// Process P26. A registered tool replaces a manifest entry with the same name (H-02 R22).
/// Keeps the registered tools in tools-registered.json; never touches a tool's folder.
/// From 1.1 it also builds the addon list (D6-01 6.1): Enabled from HakiSettings.ToolsOff, found registrations from
/// the drop folders (P30), Update available, and removed by the Uninstaller from the removal notes (P31).
/// </summary>
public sealed class ToolRegistry
{
    private readonly string _path;
    private List<ToolEntry> _registered = new();
    private IReadOnlyList<ToolEntry> _manifest = Array.Empty<ToolEntry>();

    /// <param name="path">Full path of tools-registered.json, normally %LOCALAPPDATA%\Haki\tools-registered.json.</param>
    public ToolRegistry(string path)
    {
        _path = path;
    }

    /// <summary>Every tool Haki shows, sorted by display name.</summary>
    public IReadOnlyList<ToolEntry> Tools { get; private set; } = Array.Empty<ToolEntry>();

    /// <summary>Raised after the list changes by an import or a Remove.</summary>
    public event Action? Changed;

    /// <summary>
    /// Takes the manifest's tools and reads the registered file. A registered entry that fails a check is
    /// left out with a tool message; the rest load. A missing file means no registered tools, with no message.
    /// </summary>
    public IReadOnlyList<ToolMessage> Load(IReadOnlyList<ToolEntry> manifestTools)
    {
        _manifest = manifestTools.Select(tool => tool with { Source = ToolSource.Manifest }).ToArray();
        var problems = new List<ToolMessage>();
        _registered = new List<ToolEntry>();
        if (File.Exists(_path))
        {
            RegisteredFile? file = null;
            try
            {
                file = JsonSerializer.Deserialize<RegisteredFile>(File.ReadAllText(_path), SettingsStore.Json);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                problems.Add(new ToolMessage(
                    "Registered tools",
                    "not loaded",
                    $"tools-registered.json could not be read ({ex.Message}).",
                    "Import each tool's registration file again in Settings, Haki Powered."));
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ToolEntry? entry in file?.Tools ?? Array.Empty<ToolEntry?>())
            {
                string? reason = entry is null ? "The entry is empty." : ToolManifest.EntryProblem(entry);
                if (reason is null && entry is not null && names.Add(entry.Name))
                {
                    _registered.Add(entry with { Source = ToolSource.Registered });
                }
                else
                {
                    problems.Add(new ToolMessage(
                        entry?.Name is { Length: > 0 } name ? name : "A registered tool",
                        "left out",
                        reason ?? "Another registered tool has the same name.",
                        "Import its registration file again in Settings, Haki Powered."));
                }
            }
        }

        Merge();
        return problems;
    }

    /// <summary>The tool with this display name, or null.</summary>
    public ToolEntry? Find(string name)
    {
        return Tools.FirstOrDefault(tool => tool.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The name of Haki's own row on the addon list.</summary>
    public const string HakiRowName = "Haki Suite";

    /// <summary>The tools with Enabled on, in display name order: the Haki Powered drop down and the tool page show only these.</summary>
    public IReadOnlyList<ToolEntry> EnabledTools(HakiSettings settings)
    {
        var off = new HashSet<string>(settings.ToolsOff ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        return Tools.Where(tool => !off.Contains(tool.Name)).ToArray();
    }

    /// <summary>
    /// Sorts the registration files found in the drop folders against the list. A file for a tool not on the list is
    /// found; a file for a listed tool with a different fingerprint is an update; a file with the same fingerprint is
    /// already in and is left out. When one name is found more than once, the file made last wins.
    /// </summary>
    public FoundTools Classify(IReadOnlyList<FoundFile> found)
    {
        var newest = new Dictionary<string, FoundRegistration>(StringComparer.OrdinalIgnoreCase);
        var unread = new List<FoundRegistration>();
        foreach (FoundFile file in found.Where(file => file.Kind == FoundFileKind.Registration))
        {
            FoundRegistration read = ReadFound(file);
            if (read.Reason.Length > 0)
            {
                unread.Add(read);
            }
            else if (!newest.TryGetValue(read.Name, out FoundRegistration? kept) || read.MadeAt > kept.MadeAt)
            {
                newest[read.Name] = read;
            }
        }

        var fresh = new List<FoundRegistration>(unread);
        var updates = new Dictionary<string, FoundRegistration>(StringComparer.OrdinalIgnoreCase);
        foreach (FoundRegistration read in newest.Values)
        {
            ToolEntry? listed = Find(read.Name);
            if (listed is null)
            {
                fresh.Add(read);
            }
            else if (!listed.Fingerprint.Equals(read.Fingerprint, StringComparison.OrdinalIgnoreCase))
            {
                updates[listed.Name] = read;
            }
        }

        return new FoundTools(fresh.OrderBy(read => read.Name, StringComparer.OrdinalIgnoreCase).ToArray(), updates);
    }

    /// <summary>
    /// The addon list: Haki Suite first, then every listed tool and every found file, in display name order.
    /// A row's status is, first to last: Disabled, removed by the Uninstaller, Update available, then the last
    /// fingerprint check (or not checked).
    /// </summary>
    public IReadOnlyList<AddonRow> Rows(
        HakiSettings settings,
        FoundTools found,
        IReadOnlyCollection<string> removedNames,
        IReadOnlyCollection<string> staleNames,
        IReadOnlyDictionary<string, FingerprintResult> checks,
        IReadOnlyDictionary<string, DateTimeOffset> checkedAt,
        Func<ToolEntry, string?> iconFor,
        string hakiVersion)
    {
        var off = new HashSet<string>(settings.ToolsOff ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var removed = new HashSet<string>(removedNames, StringComparer.OrdinalIgnoreCase);
        var stale = new HashSet<string>(staleNames, StringComparer.OrdinalIgnoreCase);
        var rows = new List<AddonRow>();
        foreach (ToolEntry tool in Tools)
        {
            ToolStatus status = ToolStatus.NotChecked;
            string reason = string.Empty;
            found.Updates.TryGetValue(tool.Name, out FoundRegistration? update);
            if (checks.TryGetValue(tool.Name, out FingerprintResult? check))
            {
                status = check.Outcome switch
                {
                    FingerprintResult.State.Matched => ToolStatus.Matched,
                    FingerprintResult.State.Mismatched => ToolStatus.Mismatched,
                    _ => ToolStatus.Missing,
                };
                reason = check.Reason;
            }

            if (update is not null)
            {
                status = ToolStatus.UpdateAvailable;
                reason = string.Empty;
            }

            if (removed.Contains(tool.Name))
            {
                status = ToolStatus.RemovedByUninstaller;
                reason = string.Empty;
            }

            bool enabled = !off.Contains(tool.Name);
            if (!enabled)
            {
                status = ToolStatus.Disabled;
                reason = string.Empty;
            }

            if (stale.Contains(tool.Name))
            {
                reason = reason.Length == 0 ? RemovalNotes.StaleLine : reason + " " + RemovalNotes.StaleLine;
            }

            rows.Add(new AddonRow(
                tool.Name,
                tool.Version,
                iconFor(tool),
                tool.Source,
                status,
                enabled,
                CanSwitch: true,
                CanRemove: tool.Source == ToolSource.Registered,
                update?.File.Path,
                update?.Version,
                checkedAt.TryGetValue(tool.Name, out DateTimeOffset at) ? at : null,
                reason));
        }

        foreach (FoundRegistration read in found.New)
        {
            rows.Add(new AddonRow(
                read.Name,
                read.Version,
                null,
                ToolSource.Found,
                ToolStatus.Found,
                Enabled: true,
                CanSwitch: false,
                CanRemove: false,
                read.File.Path,
                null,
                null,
                read.Reason));
        }

        var browser = new AddonRow(HakiRowName, hakiVersion, null, ToolSource.Manifest, ToolStatus.Browser, true, false, false, null, null, null, string.Empty);
        return new[] { browser }.Concat(rows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)).ToArray();
    }

    /// <summary>True when the manifest has a tool with this name, so a registration takes its place.</summary>
    public bool InManifest(string name)
    {
        return _manifest.Any(tool => tool.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Adds a registered tool, or replaces the registered one with the same name, then saves.</summary>
    public ToolMessage? Register(ToolEntry entry)
    {
        var next = _registered
            .Where(tool => !tool.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase))
            .Append(entry with { Source = ToolSource.Registered })
            .ToList();
        ToolMessage? problem = Save(next);
        if (problem is not null)
        {
            return problem;
        }

        _registered = next;
        Merge();
        Changed?.Invoke();
        return null;
    }

    /// <summary>Takes a registered tool off the list and saves. A manifest tool cannot be removed here.</summary>
    public ToolMessage? Remove(string name)
    {
        if (!_registered.Any(tool => tool.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            return new ToolMessage(
                name,
                "not removed",
                "It is not a registered tool. Tools in haki-tools.json are edited there.",
                "Edit haki-tools.json, or pick a registered tool.");
        }

        var next = _registered.Where(tool => !tool.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        ToolMessage? problem = Save(next);
        if (problem is not null)
        {
            return problem;
        }

        _registered = next;
        Merge();
        Changed?.Invoke();
        return null;
    }

    private void Merge()
    {
        var byName = new Dictionary<string, ToolEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (ToolEntry tool in _manifest)
        {
            byName[tool.Name] = tool;
        }

        foreach (ToolEntry tool in _registered)
        {
            byName[tool.Name] = tool;
        }

        Tools = byName.Values.OrderBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private ToolMessage? Save(IReadOnlyList<ToolEntry> registered)
    {
        string temp = _path + ".tmp";
        try
        {
            string? folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllText(temp, JsonSerializer.Serialize(new RegisteredFile(registered), SettingsStore.Json));
            File.Move(temp, _path, true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ToolMessage(
                "Registered tools",
                "not saved",
                $"tools-registered.json could not be written ({ex.Message}).",
                "Check that the Haki folder in AppData\\Local can be written.");
        }
    }

    private static FoundRegistration ReadFound(FoundFile file)
    {
        if (file.Text is null)
        {
            return new FoundRegistration(file, file.Stem, string.Empty, string.Empty, default, file.Problem);
        }

        try
        {
            ToolRegistration? read = JsonSerializer.Deserialize<ToolRegistration>(file.Text, SettingsStore.Json);
            if (read is null || string.IsNullOrWhiteSpace(read.Name))
            {
                return new FoundRegistration(file, file.Stem, string.Empty, string.Empty, default, "It is not a registration file.");
            }

            return new FoundRegistration(file, read.Name, read.Version ?? string.Empty, read.Fingerprint ?? string.Empty, read.MadeAt, string.Empty);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return new FoundRegistration(file, file.Stem, string.Empty, string.Empty, default, $"It is not a registration file ({ex.Message}).");
        }
    }

    /// <summary>The file's outer shape: { "tools": [ entries ] }. Nested because only the registry reads it.</summary>
    private sealed record RegisteredFile(IReadOnlyList<ToolEntry?>? Tools);

    /// <summary>
    /// One registration file found in a drop folder, as far as the registry reads it to sort it. The full checks run
    /// only at Import all, Update or Apply (P27). Nested because only the registry makes it; the bridge reads it.
    /// </summary>
    /// <param name="File">The file as found.</param>
    /// <param name="Name">The tool's display name in the file, or the file's stem when unread.</param>
    /// <param name="Version">The version in the file; may be empty.</param>
    /// <param name="Fingerprint">The fingerprint in the file; may be empty.</param>
    /// <param name="MadeAt">The file's madeAt.</param>
    /// <param name="Reason">Plain words when the file could not be read; empty otherwise.</param>
    public sealed record FoundRegistration(FoundFile File, string Name, string Version, string Fingerprint, DateTimeOffset MadeAt, string Reason);

    /// <summary>The found registrations sorted: new tools, and updates by listed tool name. Nested because only the registry makes it.</summary>
    /// <param name="New">Files for tools not on the list, and files that could not be read.</param>
    /// <param name="Updates">Files for listed tools with a different fingerprint, by the listed tool's name.</param>
    public sealed record FoundTools(IReadOnlyList<FoundRegistration> New, IReadOnlyDictionary<string, FoundRegistration> Updates);
}
