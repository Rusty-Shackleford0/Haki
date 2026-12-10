using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Haki.Contracts;
using Haki.Settings;

namespace Haki.Powered;

/// <summary>
/// Checks registration files and registers the ones that pass. Process P27.
/// Every check runs before anything changes (H-01 11.2); nothing is registered until the operator
/// presses Import. Haki computes the fingerprint and compares it to the file's value, and never
/// registers its own value (H-02 R2, R22). Haki reads the tool's folders and writes nothing there.
/// From 1.1: files up to 25 MB (operator 00:53); a root that is or holds Haki's working folder is a hard fail at the
/// root folder check (operator 00:55); Import all and Update take files from the drop folders (D6-01 6.3); and files
/// dropped on the patch drop zone open as patch cards in the same open import (D6-01 6.4). From 1.2 a package Apply
/// imports the registration it wrote in the same click, with every check here and no second click (D8R6, R22 as amended
/// in D8-02); every other import still needs the operator's Import or Update.
/// </summary>
public sealed class ToolImporter
{
    /// <summary>Largest registration file accepted (operator 00:53).</summary>
    public const long MaxFileBytes = DropFolderReader.MaxFileBytes;

    /// <summary>Largest icon accepted (H-02 R23).</summary>
    public const long MaxIconBytes = 1024 * 1024;

    /// <summary>Longest display name accepted.</summary>
    public const int MaxNameLength = 40;

    private readonly ToolRegistry _registry;
    private readonly IReadOnlyList<string> _keepOut;
    private readonly List<Pending> _open = new();
    private readonly Dictionary<string, PatchCard> _dropped = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="registry">The tool registry (P26) that keeps accepted tools.</param>
    /// <param name="keepOut">Folders a tool's root may not be in or contain: Haki's own folder, the folder above it,
    /// %LOCALAPPDATA%\Haki, and from 1.1 Haki's working folder when Haki runs from its bin folder (DropFolderReader.WorkingFolder).</param>
    public ToolImporter(ToolRegistry registry, IReadOnlyList<string> keepOut)
    {
        _registry = registry;
        _keepOut = keepOut.Select(Folder).ToArray();
    }

    /// <summary>The reports for the import now open, in the order the files came, or null when none is open.</summary>
    public IReadOnlyList<ToolImportReport>? Reports => _open.Count == 0 ? null : _open.Select(item => item.Report).ToArray();

    /// <summary>
    /// Checks one registration file and adds its report to the open import. A finished import (applied or
    /// cancelled) is closed first, so a new pick starts a new report. The same file name checked twice keeps the newer report.
    /// </summary>
    public async Task<ToolImportReport> CheckAsync(string fileName, string fileText)
    {
        if (_open.Any(item => item.Report.Outcome is ToolImportReport.State.Imported or ToolImportReport.State.Cancelled))
        {
            _open.Clear();
            _dropped.Clear();
        }

        Pending checkedFile = await Task.Run(() => Check(fileName, fileText));
        _open.RemoveAll(item => item.Report.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));
        _open.Add(checkedFile);
        return checkedFile.Report;
    }

    /// <summary>
    /// Import all (D6-01 6.3): checks every given drop folder file into the open import, so one report shows them all.
    /// Nothing is registered until Apply.
    /// </summary>
    public async Task<IReadOnlyList<ToolImportReport>> CheckAllAsync(IReadOnlyList<(string FileName, string FileText)> files)
    {
        var reports = new List<ToolImportReport>();
        foreach (var (fileName, fileText) in files)
        {
            reports.Add(await CheckAsync(fileName, fileText));
        }

        return reports;
    }

    /// <summary>
    /// Update (D6-01 6.3): checks one drop folder file for a registered tool and, when every check passes, registers it
    /// at once in place of the old entry and its fingerprint (R22). Other files in the open import are left as they are.
    /// </summary>
    public async Task<IReadOnlyList<ToolMessage>> UpdateAsync(string fileName, string fileText)
    {
        ToolImportReport report = await CheckAsync(fileName, fileText);
        if (report.Outcome != ToolImportReport.State.Ready)
        {
            return new[] { new ToolMessage(report.Name ?? fileName, "not updated", report.Reason, "Fix the registration file, then Check for new.") };
        }

        int at = _open.FindIndex(item => item.Report.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));
        return new[] { ApplyAt(at) };
    }

    /// <summary>
    /// The import step of a package Apply (D8R6), called by the package runner (P34) through the bridge, on the
    /// window's thread: checks the registration file the Apply just wrote with every H-01 11.2 check and, when every
    /// check passes, registers it at once, new tool or update, so the tool shows Matched with no second click. Other
    /// files in the open import are left as they are. Returns null when it registered, else why not; nothing is
    /// registered then, and the runner puts the Apply back.
    /// </summary>
    public async Task<ToolMessage?> ImportAppliedAsync(string fileName, string fileText)
    {
        ToolImportReport report = await CheckAsync(fileName, fileText);
        if (report.Outcome != ToolImportReport.State.Ready)
        {
            return new ToolMessage(report.Name ?? fileName, "not imported", report.Reason, "Read the run card; the Apply was put back. Drop the package again.");
        }

        int at = _open.FindIndex(item => item.Report.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));
        ToolMessage done = ApplyAt(at);
        return _open[at].Report.Outcome == ToolImportReport.State.Imported ? null : done;
    }

    /// <summary>
    /// A registration file dropped on the patch drop zone or picked with Choose files (D6-01 6.4): checked into the open
    /// import like any other, and shown as a patch card. Apply registers it with the rest.
    /// </summary>
    public async Task<ToolImportReport> CheckDroppedAsync(string fileName, string fileText)
    {
        ToolImportReport report = await CheckAsync(fileName, fileText);
        ToolRegistration? file = null;
        try
        {
            file = JsonSerializer.Deserialize<ToolRegistration>(fileText, SettingsStore.Json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // The report already says why the file could not be read; the card shows no new values.
        }

        // Kind and the old values are taken now, before Apply, so the card keeps saying what the file was.
        string? name = report.Name;
        ToolEntry? listed = string.IsNullOrWhiteSpace(name) ? null : _registry.Find(name);
        PatchKind? kind = string.IsNullOrWhiteSpace(name)
            ? null
            : listed is null
                ? PatchKind.NewTool
                : listed.Fingerprint.Equals(file?.Fingerprint ?? string.Empty, StringComparison.OrdinalIgnoreCase) ? PatchKind.Same : PatchKind.Patch;
        _dropped[fileName] = new PatchCard(report, kind, null, listed?.Version, file?.Version, listed?.Fingerprint, file?.Fingerprint);
        return report;
    }

    /// <summary>
    /// The patch cards for the dropped files in the open import, in the order dropped, or null when none: new tool, patch
    /// or same, old and new version and fingerprint side by side, and the report. Icons are filled by the bridge.
    /// </summary>
    public IReadOnlyList<PatchCard>? Patches
    {
        get
        {
            var cards = _open
                .Where(item => _dropped.ContainsKey(item.Report.FileName))
                .Select(item => _dropped[item.Report.FileName] with { Report = item.Report })
                .ToArray();
            return cards.Length == 0 ? null : cards;
        }
    }

    /// <summary>The entry a checked file would register, for its icon on a patch card, or null when it did not pass.</summary>
    public ToolEntry? EntryFor(string fileName)
    {
        return _open.FirstOrDefault(item => item.Report.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase))?.Entry;
    }

    /// <summary>
    /// Registers every Ready file in the open import. Returns one message per file for the Activity log.
    /// </summary>
    public IReadOnlyList<ToolMessage> Apply()
    {
        var messages = new List<ToolMessage>();
        for (int i = 0; i < _open.Count; i++)
        {
            if (_open[i].Report.Outcome == ToolImportReport.State.Ready && _open[i].Entry is not null)
            {
                messages.Add(ApplyAt(i));
            }
        }

        return messages;
    }

    private ToolMessage ApplyAt(int i)
    {
        Pending item = _open[i];
        ToolEntry entry = item.Entry!;
        bool patch = _registry.Find(entry.Name) is not null;
        ToolMessage? problem = _registry.Register(entry);
        if (problem is not null)
        {
            _open[i] = item with { Report = item.Report with { Outcome = ToolImportReport.State.HeldBack, Reason = problem.Reason } };
            return problem;
        }

        _open[i] = item with { Report = item.Report with { Outcome = ToolImportReport.State.Imported } };
        return new ToolMessage(
            entry.Name,
            patch ? "updated" : "registered",
            item.Report.ReplacesManifestEntry
                ? "Its fingerprint matched, and it takes the place of its haki-tools.json entry."
                : patch ? "Its fingerprint matched, and it replaces the registered entry and its fingerprint." : "Its fingerprint matched.",
            "Find it in Haki Powered and on the tool page.");
    }

    /// <summary>Closes the open import without registering anything.</summary>
    public ToolMessage Cancel()
    {
        for (int i = 0; i < _open.Count; i++)
        {
            if (_open[i].Report.Outcome == ToolImportReport.State.Ready)
            {
                _open[i] = _open[i] with { Report = _open[i].Report with { Outcome = ToolImportReport.State.Cancelled } };
            }
        }

        return new ToolMessage("Tool import", "cancelled", "Nothing was registered.", "Pick the files again when ready.");
    }

    private Pending Check(string fileName, string fileText)
    {
        var checks = new List<ToolImportReport.Check>();

        if (Encoding.UTF8.GetByteCount(fileText) > MaxFileBytes)
        {
            return HeldBack(fileName, null, checks, "file size", "The file is larger than 25 MB.");
        }

        checks.Add(Passed("file size"));

        ToolRegistration? file;
        try
        {
            file = JsonSerializer.Deserialize<ToolRegistration>(fileText, SettingsStore.Json);
        }
        catch (JsonException ex)
        {
            return HeldBack(fileName, null, checks, "readable", $"It is not a registration file ({ex.Message}).");
        }

        if (file is null || file.ToolFolders is null)
        {
            return HeldBack(fileName, null, checks, "readable", "It is not a registration file.");
        }

        checks.Add(Passed("readable"));

        if (file.Format != ToolRegistration.FormatName || file.FormatVersion != ToolRegistration.CurrentFormatVersion)
        {
            return HeldBack(fileName, file.Name, checks, "format", $"It must be format \"{ToolRegistration.FormatName}\" version {ToolRegistration.CurrentFormatVersion}.");
        }

        checks.Add(Passed("format"));

        string? nameProblem = NameProblem(file.Name);
        if (nameProblem is not null)
        {
            return HeldBack(fileName, file.Name, checks, "name", nameProblem);
        }

        checks.Add(Passed("name"));

        var entry = new ToolEntry(
            file.Name,
            file.RootFolder,
            file.ProgramPath,
            file.ToolFolders,
            file.Fingerprint,
            file.Version ?? string.Empty,
            string.IsNullOrWhiteSpace(file.IconPath) ? null : file.IconPath,
            ToolSource.Registered);

        string? shapeProblem = ToolManifest.EntryProblem(entry);
        if (shapeProblem is not null)
        {
            return HeldBack(fileName, file.Name, checks, "paths", shapeProblem);
        }

        checks.Add(Passed("paths"));

        if (string.IsNullOrEmpty(file.Fingerprint) || file.Fingerprint.Length != 64 || !file.Fingerprint.All(Uri.IsHexDigit))
        {
            return HeldBack(fileName, file.Name, checks, "fingerprint value", "The fingerprint must be 64 hex characters from haki-fingerprint.ps1 -Register.");
        }

        checks.Add(Passed("fingerprint value"));

        string root = Folder(file.RootFolder);
        if (!Directory.Exists(root))
        {
            return HeldBack(fileName, file.Name, checks, "root folder", $"{file.RootFolder} is not on this machine.");
        }

        foreach (string keep in _keepOut)
        {
            if (Within(root, keep) || Within(keep, root))
            {
                return HeldBack(fileName, file.Name, checks, "root folder", "A tool's root may not be Haki's own folder, Haki's working folder or Haki's data folder, or hold any of them.");
            }
        }

        checks.Add(Passed("root folder"));

        string program = Path.GetFullPath(Path.Combine(root, file.ProgramPath));
        if (!program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(program))
        {
            return HeldBack(fileName, file.Name, checks, "program", $"{file.ProgramPath} must be an .exe inside the root.");
        }

        checks.Add(Passed("program"));

        string? missingFolder = file.ToolFolders.FirstOrDefault(folder => !Directory.Exists(Path.Combine(root, folder)));
        if (missingFolder is not null)
        {
            return HeldBack(fileName, file.Name, checks, "tool folders", $"The folder {missingFolder} is not in the root.");
        }

        checks.Add(Passed("tool folders"));

        if (entry.IconPath is not null)
        {
            string? iconProblem = IconProblem(root, entry.IconPath);
            if (iconProblem is not null)
            {
                return HeldBack(fileName, file.Name, checks, "icon", iconProblem);
            }

            checks.Add(Passed("icon"));
        }

        FingerprintResult computed = ToolFingerprint.Check(entry, root);
        if (computed.Outcome != FingerprintResult.State.Matched)
        {
            checks.Add(new ToolImportReport.Check("fingerprint match", false, computed.Reason));
            return new Pending(
                new ToolImportReport(
                    fileName,
                    file.Name,
                    checks,
                    computed.Computed,
                    ToolImportReport.State.HeldBack,
                    "The fingerprint Haki computed does not match the file. Run haki-fingerprint.ps1 -Register for this tool again and import the new file.",
                    _registry.InManifest(file.Name)),
                null);
        }

        checks.Add(Passed("fingerprint match"));
        return new Pending(
            new ToolImportReport(fileName, file.Name, checks, computed.Computed, ToolImportReport.State.Ready, string.Empty, _registry.InManifest(file.Name)),
            entry);
    }

    private static string? NameProblem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim() != name)
        {
            return "The name must not be empty or start or end with a space.";
        }

        if (name.Length > MaxNameLength)
        {
            return $"The name must be {MaxNameLength} characters or fewer.";
        }

        return name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            ? "The name must not hold path characters such as \\ / : * ? \" < > |."
            : null;
    }

    private static string? IconProblem(string root, string iconPath)
    {
        if (Path.IsPathRooted(iconPath) || iconPath.Replace('\\', '/').Split('/').Any(part => part == ".."))
        {
            return "iconPath must be a path inside the root, with no \"..\" in it.";
        }

        if (!iconPath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
        {
            return "iconPath must name an .ico file.";
        }

        var icon = new FileInfo(Path.Combine(root, iconPath));
        if (!icon.Exists)
        {
            return $"The icon {iconPath} is not in the root.";
        }

        return icon.Length > MaxIconBytes ? "The icon is larger than 1 MB." : null;
    }

    private static bool Within(string folder, string container)
    {
        return folder.StartsWith(container, StringComparison.OrdinalIgnoreCase);
    }

    private static string Folder(string path)
    {
        return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    }

    private static ToolImportReport.Check Passed(string what)
    {
        return new ToolImportReport.Check(what, true, string.Empty);
    }

    private Pending HeldBack(string fileName, string? name, List<ToolImportReport.Check> checks, string what, string reason)
    {
        checks.Add(new ToolImportReport.Check(what, false, reason));
        bool replaces = !string.IsNullOrWhiteSpace(name) && _registry.InManifest(name);
        return new Pending(new ToolImportReport(fileName, name, checks, null, ToolImportReport.State.HeldBack, reason, replaces), null);
    }

    /// <summary>One file in the open import: its report and, when Ready, the entry to register. Nested because only the importer holds it.</summary>
    private sealed record Pending(ToolImportReport Report, ToolEntry? Entry);
}
