using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Haki.Contracts;
using Haki.Powered;

namespace Haki.Packages;

/// <summary>
/// Opens a tool package and runs the checks of D7-01 3.1 in order, stopping at the first that fails. Process P19.
/// Reads the zip's directory and streams each entry with the platform zip reader; nothing is extracted to check it
/// (D7-02 D7B1). Open runs checks 1 to 5 and the value part of check 6, and reads what is installed under the same
/// name; the bridge then runs pre-flight for the needs, and Finish settles check 6 and runs checks 7 and 8.
/// The fingerprint follows the H-01 section 6 rule exactly as the tool fingerprint (P9) computes it on disk.
/// Reads only; writes nothing anywhere.
/// </summary>
public sealed class PackageReader
{
    /// <summary>The largest package, 2 GB (D7-01 open item 3).</summary>
    public const long MaxPackageBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>The most a package may unpack to, 4 GB.</summary>
    public const long MaxUnpackedBytes = 4L * 1024 * 1024 * 1024;

    /// <summary>The most entries a package may hold.</summary>
    public const int MaxEntries = 20000;

    /// <summary>No entry may unpack to more than this many times its packed size (zip bomb).</summary>
    public const long MaxRatio = 100;

    /// <summary>The largest manifest read, 1 MB.</summary>
    public const long MaxManifestBytes = 1024 * 1024;

    /// <summary>The largest icon, 1 MB.</summary>
    public const long MaxIconBytes = 1024 * 1024;

    /// <summary>The largest installed registration read for its version, 64 KB.</summary>
    public const long MaxRegistrationBytes = 64 * 1024;

    /// <summary>Haki's folder in Programs; a Haki Desktop without it has no Haki installed yet.</summary>
    public const string HakiFolder = "Haki Suite 1.0";

    /// <summary>Names that install as payloads and never as packages (D7-01 3.1 check 5).</summary>
    public static readonly IReadOnlyList<string> ReservedNames = new[] { HakiFolder, "Haki Uninstaller" };

    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly char[] EntryBad = { '<', '>', '"', '|', '?', '*' };

    private static readonly Regex VersionText = new(@"^([0-9A-Za-z][0-9A-Za-z._+-]{0,39})?\z", RegexOptions.CultureInvariant);

    private static readonly EnumerationOptions Walk = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
    };

    private readonly HakiDesktopPlace _root;
    private readonly ToolFingerprint _fingerprint;
    private readonly ProgramGuard _programs;
    private readonly UninstallerGuard _uninstaller;
    private readonly InstallerGuard _installer;

    public PackageReader(HakiDesktopPlace root, ToolFingerprint fingerprint, ProgramGuard programs, UninstallerGuard uninstaller, InstallerGuard installer)
    {
        _root = root;
        _fingerprint = fingerprint;
        _programs = programs;
        _uninstaller = uninstaller;
        _installer = installer;
    }

    /// <summary>True when the file name ends .haki-package.zip and has a name before it.</summary>
    public static bool HasPackageEnding(string path)
    {
        string name = Path.GetFileName(path);
        return name.Length > PackageManifest.FileEnding.Length && name.EndsWith(PackageManifest.FileEnding, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Why one entry name may not be unpacked, or null when it may (D7-01 3.1 check 3). Shared with the package
    /// unpacker (P20), which asks again as it writes each entry (D7-02 D7B2). Back slashes count as folder marks.
    /// </summary>
    public static string? EntryProblem(string fullName, int externalAttributes)
    {
        if (string.IsNullOrEmpty(fullName))
        {
            return "has no name.";
        }

        string name = fullName.Replace('\\', '/');
        if (name.StartsWith('/'))
        {
            return "is a rooted path.";
        }

        if (name.Contains(':'))
        {
            return "names a drive or a colon stream.";
        }

        if (name.Any(c => c < ' ' || Array.IndexOf(EntryBad, c) >= 0))
        {
            return "has a character Windows does not allow in a path.";
        }

        foreach (string part in name.TrimEnd('/').Split('/'))
        {
            if (part.Length == 0)
            {
                return "has an empty folder name.";
            }

            if (part is "." or "..")
            {
                return "climbs out of its folder.";
            }

            if (part.EndsWith('.') || part.EndsWith(' ') || part.StartsWith(' '))
            {
                return "has a name that starts with a space or ends in a dot or a space, which Windows changes.";
            }

            if (DeviceNames.Contains(part.Split('.')[0].TrimEnd(' ')))
            {
                return "uses a Windows device name.";
            }
        }

        uint attributes = unchecked((uint)externalAttributes);
        if (((attributes >> 16) & 0xF000) == 0xA000 || (attributes & (uint)FileAttributes.ReparsePoint) != 0)
        {
            return "is a link.";
        }

        return null;
    }

    /// <summary>
    /// Checks 1 to 5 and the value part of check 6, in order, stopping at the first that fails; then reads what is
    /// installed under the package's name. Check 6 is left Running for pre-flight, 7 and 8 NotRun. Never throws.
    /// </summary>
    public PackageReading Open(string fullPath)
    {
        var sheet = new Sheet(Guid.NewGuid().ToString("N"), Path.GetFileName(fullPath), fullPath);
        if (!HasPackageEnding(fullPath))
        {
            sheet.Problem = new ToolMessage(sheet.FileName, "refused", "It is not a *.haki-package.zip, and the drop zone takes tool packages only.", "Make one with make-package.ps1. A payload zip goes in the Payload folder through make-payload.ps1.");
            return sheet.Reading(null, null, null);
        }

        PackageCheck current = PackageCheck.Size;
        PackageManifest? manifest = null;
        PayloadItem? item = null;
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists)
            {
                return sheet.Fail(current, "The file is not there any more.", "Drop it again.");
            }

            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return sheet.Fail(current, "It is a link to another place.", "Drop the package file itself.");
            }

            sheet.Size = info.Length;
            if (info.Length > MaxPackageBytes)
            {
                return sheet.Fail(current, $"It is {SizeText(info.Length)}, and a package may be at most 2 GB.", "Package a smaller tool.");
            }

            sheet.Pass(current, SizeText(info.Length));

            current = PackageCheck.Zip;
            using ZipArchive zip = ZipFile.OpenRead(fullPath);
            if (zip.Entries.Count > MaxEntries)
            {
                return sheet.Fail(current, $"It holds {zip.Entries.Count.ToString(CultureInfo.InvariantCulture)} entries, and a package may hold at most 20000.", "Package fewer files.");
            }

            long total = 0;
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                total += entry.Length;
                if (entry.Length > 0 && entry.Length > MaxRatio * Math.Max(entry.CompressedLength, 1))
                {
                    return sheet.Fail(current, $"{entry.FullName} unpacks to more than 100 times its packed size, which is how a zip bomb looks.", "Make the package again with make-package.ps1.");
                }
            }

            if (total > MaxUnpackedBytes)
            {
                return sheet.Fail(current, $"It unpacks to {SizeText(total)}, and a package may unpack to at most 4 GB.", "Package a smaller tool.");
            }

            sheet.Pass(current, $"{zip.Entries.Count.ToString(CultureInfo.InvariantCulture)} entries, {SizeText(total)} unpacked");

            current = PackageCheck.Entries;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int manifests = 0;
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string? why = EntryProblem(entry.FullName, entry.ExternalAttributes);
                if (why is not null)
                {
                    return sheet.Fail(current, $"{entry.FullName} {why}", "Make the package again with make-package.ps1.");
                }

                string name = entry.FullName.Replace('\\', '/');
                bool isFolder = name.EndsWith('/');
                string key = name.TrimEnd('/');
                if (!keys.Add(key))
                {
                    return sheet.Fail(current, $"{entry.FullName} is listed twice, or differs from another entry only in case.", "Make the package again with make-package.ps1.");
                }

                if (key == PackageManifest.EntryName && !isFolder)
                {
                    manifests++;
                }
                else if (key != "tool" && !key.StartsWith(PackageManifest.ToolPrefix, StringComparison.Ordinal))
                {
                    return sheet.Fail(current, $"{entry.FullName} is outside tool/, and a package holds only haki-package.json and tool/.", "Make the package again with make-package.ps1.");
                }

                if (isFolder)
                {
                    folders.Add(key);
                }
                else
                {
                    files.Add(key, entry);
                }

                for (int slash = key.IndexOf('/'); slash > 0; slash = key.IndexOf('/', slash + 1))
                {
                    folders.Add(key[..slash]);
                }
            }

            if (manifests != 1)
            {
                return sheet.Fail(current, "It has no haki-package.json at its top.", "Make the package with make-package.ps1.");
            }

            string? both = files.Keys.FirstOrDefault(folders.Contains);
            if (both is not null)
            {
                return sheet.Fail(current, $"It names {both} as both a file and a folder.", "Make the package again with make-package.ps1.");
            }

            sheet.Pass(current, $"{files.Count.ToString(CultureInfo.InvariantCulture)} files, all under tool/");

            current = PackageCheck.Manifest;
            ZipArchiveEntry manifestEntry = files[PackageManifest.EntryName];
            if (manifestEntry.Length > MaxManifestBytes)
            {
                return sheet.Fail(current, "Its haki-package.json is larger than 1 MB.", "Make the package again with make-package.ps1.");
            }

            try
            {
                manifest = JsonSerializer.Deserialize<PackageManifest>(ReadAll(manifestEntry), PackageRules.Json);
            }
            catch (JsonException ex)
            {
                return sheet.Fail(current, $"Its haki-package.json could not be read ({ex.Message}).", "Make the package again with make-package.ps1.");
            }

            string? manifestProblem = ManifestProblem(manifest, files);
            if (manifestProblem is not null)
            {
                return sheet.Fail(current, manifestProblem, "Make the package again with make-package.ps1.");
            }

            sheet.Name = manifest!.Name;
            sheet.PackageVersion = manifest.Version;
            sheet.PackageFingerprint = manifest.Fingerprint;
            sheet.Card = manifest.Card;
            if (manifest.IconPath is not null)
            {
                sheet.IconData = "data:image/x-icon;base64," + Convert.ToBase64String(ReadAll(files[PackageManifest.ToolPrefix + Slashes(manifest.IconPath)]));
            }

            sheet.Pass(current, $"{manifest.Name} {manifest.Version}".TrimEnd());

            current = PackageCheck.Reserved;
            if (ReservedNames.Any(r => r.Equals(manifest.Name, StringComparison.OrdinalIgnoreCase)))
            {
                return sheet.Fail(current, $"{manifest.Name} is the name of Haki Suite or the Uninstaller, which install as payloads only.", "Install it from the Install card.");
            }

            sheet.Pass(current, null);

            current = PackageCheck.Needs;
            var (checkedItem, needsProblem) = PackageRules.CheckPackageNeeds(ToItem(manifest, sheet.FileName));
            if (needsProblem is not null)
            {
                return sheet.Fail(current, needsProblem, "Fix its requires in card-text.json, then make the package again.");
            }

            item = checkedItem;
            sheet.Set(current, PackageCheckState.Running, null, $"{item!.Requires!.Count.ToString(CultureInfo.InvariantCulture)} needs");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            return sheet.Fail(current, $"It could not be read ({ex.Message}).", "Close anything using the file, then drop it again.");
        }

        string root = _root.CurrentRoot;
        bool placed = PlaceProblem(root) is null;
        if (placed)
        {
            ReadInstalled(sheet, root, manifest);
        }

        return sheet.Reading(manifest, item, placed ? root : null);
    }

    /// <summary>
    /// Settles check 6 from the package's pre-flight results, then runs check 7 (fingerprint in the zip) and check 8
    /// (guards), stopping at the first that fails, and decides whether Apply is offered. Never throws.
    /// </summary>
    public PackageReading Finish(PackageReading reading, IReadOnlyList<PreflightResult> needs)
    {
        PackageCard card = reading.Card;
        if (reading.Manifest is null || reading.Item is null || card.Checks[(int)PackageCheck.Needs].State != PackageCheckState.Running)
        {
            return reading;
        }

        var sheet = Sheet.From(card);
        PackageManifest manifest = reading.Manifest;
        PayloadItem item = reading.Item;
        var mine = needs.Where(r => r.Item == item.Name).ToArray();
        sheet.Needs = mine;

        Requirement[] blocks = item.Requires!.Where(r => r.Level == RequirementLevel.Block).ToArray();
        PreflightResult? held = mine.FirstOrDefault(r => r.State is PreflightState.NotReady or PreflightState.WaitingOn
            && blocks.Any(b => b.Check == r.Check && string.Equals(b.Value, r.Value, StringComparison.Ordinal)));
        if (held is not null)
        {
            string what = held.Value is null ? held.Check.ToString() : held.Check + " " + held.Value;
            return sheet.Fail(PackageCheck.Needs, $"{what} is not ready, and the package marks it Block. {held.Reason}".TrimEnd(), "Follow its fix on the card, then drop the package again.", reading);
        }

        int unmet = mine.Count(r => r.State != PreflightState.Ready);
        sheet.Pass(PackageCheck.Needs, $"{mine.Length.ToString(CultureInfo.InvariantCulture)} needs, {unmet.ToString(CultureInfo.InvariantCulture)} not ready");

        try
        {
            var (computed, count, problem) = ZipFingerprint(card.FullPath, manifest);
            if (problem is not null)
            {
                return sheet.Fail(PackageCheck.Fingerprint, problem, "Make the package again with make-package.ps1.", reading);
            }

            if (computed != manifest.Fingerprint || count != manifest.FileCount)
            {
                return sheet.Fail(PackageCheck.Fingerprint, $"Its files fingerprint as {computed} ({count.ToString(CultureInfo.InvariantCulture)} files), and its manifest says {manifest.Fingerprint} ({manifest.FileCount.ToString(CultureInfo.InvariantCulture)} files).", "Make the package again with make-package.ps1.", reading);
            }

            sheet.Pass(PackageCheck.Fingerprint, computed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            return sheet.Fail(PackageCheck.Fingerprint, $"It could not be read ({ex.Message}).", "Close anything using the file, then drop it again.", reading);
        }

        string root = _root.CurrentRoot;
        ToolMessage? guard = PlaceProblem(root)
            ?? _uninstaller.Check(manifest.Name, "Close Haki Uninstaller, then press Apply again.")
            ?? _installer.Check(manifest.Name, "Close Haki Suite Installer, then press Apply again.")
            ?? InstalledProblem(root, manifest);
        if (guard is not null)
        {
            sheet.Set(PackageCheck.Guards, PackageCheckState.Failed, guard, null);
            sheet.Problem = guard;
            return sheet.Reading(manifest, item, null);
        }

        sheet.Pass(PackageCheck.Guards, "Haki may stay open");
        ReadInstalled(sheet, root, manifest);
        if (sheet.Kind == PackageKind.SameAsInstalled)
        {
            sheet.Problem = new ToolMessage(manifest.Name, "same as installed", $"Programs\\{manifest.Name} already has this fingerprint.", "Nothing to apply.");
        }
        else
        {
            sheet.CanApply = sheet.Kind is PackageKind.NewTool or PackageKind.Update;
        }

        return sheet.Reading(manifest, item, root);
    }

    /// <summary>The package as a payload item, for pre-flight and the registration writer (P10). It has no payload zip.</summary>
    public static PayloadItem ToItem(PackageManifest manifest, string fileName)
    {
        PackageCardText? card = manifest.Card;
        return new PayloadItem(
            manifest.Name,
            PayloadKind.Tool,
            manifest.Version,
            fileName,
            string.Empty,
            manifest.Name,
            manifest.ProgramPath,
            string.Empty,
            manifest.ToolFolders,
            manifest.IconPath,
            null,
            null,
            card?.GlowWords ?? manifest.Name,
            card?.Lines ?? Array.Empty<string>(),
            card?.Needs ?? Array.Empty<string>(),
            card?.OperatorLines ?? Array.Empty<string>(),
            manifest.Requires ?? Array.Empty<Requirement>());
    }

    /// <summary>Null when Haki Desktop is found by place with Haki in it, else why not.</summary>
    public ToolMessage? PlaceProblem(string root)
    {
        ToolMessage? problem = _root.Check(root);
        if (problem is not null)
        {
            return problem;
        }

        return Directory.Exists(Path.Combine(ShortcutMaker.Programs(root), HakiFolder))
            ? null
            : new ToolMessage("Haki Desktop", "not found", $"There is no Haki Suite in {root}.", "Install Haki first from the Install card, then drop the package again.");
    }

    private ToolMessage? InstalledProblem(string root, PackageManifest manifest)
    {
        string installed = Path.Combine(ShortcutMaker.Programs(root), manifest.Name);
        if (File.Exists(installed))
        {
            return new ToolMessage(manifest.Name, "held back", $"A file named {manifest.Name} is in Programs, where its folder goes.", "Move that file out of Programs, then drop the package again.");
        }

        if (!Directory.Exists(installed))
        {
            return null;
        }

        if (new DirectoryInfo(installed).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return new ToolMessage(manifest.Name, "held back", $"Programs\\{manifest.Name} is a link to another place.", "Move it out of Programs, then drop the package again.");
        }

        // Every program inside the installed copy, by full path: a running one holds the update back (P7).
        foreach (string exe in Directory.EnumerateFiles(installed, "*.exe", Walk))
        {
            ToolMessage? running = _programs.Check(manifest.Name, exe);
            if (running is not null)
            {
                return running with { Next = $"Close {manifest.Name}, then press Apply again." };
            }
        }

        return null;
    }

    private void ReadInstalled(Sheet sheet, string root, PackageManifest? manifest)
    {
        if (manifest is null)
        {
            return;
        }

        string installed = Path.Combine(ShortcutMaker.Programs(root), manifest.Name);
        sheet.InstalledVersion = InstalledVersion(Path.Combine(ShortcutMaker.Registrations(root), manifest.Name + ".haki-tool.json"));
        if (!Directory.Exists(installed))
        {
            sheet.Kind = File.Exists(installed) ? null : PackageKind.NewTool;
            sheet.InstalledFingerprint = null;
            return;
        }

        if (new DirectoryInfo(installed).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            sheet.Kind = null;
            return;
        }

        var (fingerprint, _, _) = _fingerprint.Compute(manifest.Name, installed, manifest.ToolFolders);
        sheet.InstalledFingerprint = fingerprint;
        sheet.Kind = fingerprint == manifest.Fingerprint ? PackageKind.SameAsInstalled : PackageKind.Update;
    }

    private static string? InstalledVersion(string registration)
    {
        try
        {
            if (!File.Exists(registration) || new FileInfo(registration).Length > MaxRegistrationBytes)
            {
                return null;
            }

            return JsonSerializer.Deserialize<ToolRegistration>(File.ReadAllText(registration), PackageRules.Json)?.Version;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static string? ManifestProblem(PackageManifest? manifest, IReadOnlyDictionary<string, ZipArchiveEntry> files)
    {
        if (manifest is null)
        {
            return "Its haki-package.json is empty.";
        }

        if (manifest.Format != PackageManifest.FormatName || manifest.FormatVersion != PackageManifest.CurrentFormatVersion)
        {
            return $"Its haki-package.json is not a {PackageManifest.FormatName} file, version {PackageManifest.CurrentFormatVersion.ToString(CultureInfo.InvariantCulture)}.";
        }

        if (!PackageRules.IsPlainName(manifest.Name) || manifest.Name.StartsWith('.'))
        {
            return "Its name must be 1 to 40 characters with no path characters, and may not start with a dot.";
        }

        if (manifest.Version is null || !VersionText.IsMatch(manifest.Version))
        {
            return "Its version must be empty, or up to 40 letters, digits and . _ + - starting with a letter or digit.";
        }

        if (!PackageRules.IsSafeRelative(manifest.ProgramPath) || !manifest.ProgramPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return "Its program must be an .exe inside tool/.";
        }

        if (manifest.ToolFolders is null || manifest.ToolFolders.Count == 0 || !manifest.ToolFolders.All(PackageRules.IsSafeRelative))
        {
            return "Its tool folders must be listed, each inside tool/.";
        }

        string[] toolFolders = manifest.ToolFolders.Select(Slashes).ToArray();
        if (toolFolders.Distinct(StringComparer.OrdinalIgnoreCase).Count() != toolFolders.Length)
        {
            return "Its tool folders list one folder twice.";
        }

        string program = Slashes(manifest.ProgramPath);
        if (!toolFolders.Any(f => program.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase)))
        {
            return $"Its program {manifest.ProgramPath} is not inside one of its tool folders.";
        }

        if (!files.ContainsKey(PackageManifest.ToolPrefix + program))
        {
            return $"Its program {manifest.ProgramPath} is not in the zip.";
        }

        string? empty = toolFolders.FirstOrDefault(f => !files.Keys.Any(k => k.StartsWith(PackageManifest.ToolPrefix + f + "/", StringComparison.OrdinalIgnoreCase)));
        if (empty is not null)
        {
            return $"Its tool folder {empty} has no files in the zip.";
        }

        if (manifest.IconPath is not null)
        {
            if (!PackageRules.IsSafeRelative(manifest.IconPath) || !manifest.IconPath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
            {
                return "Its icon must be an .ico inside tool/.";
            }

            if (!files.TryGetValue(PackageManifest.ToolPrefix + Slashes(manifest.IconPath), out ZipArchiveEntry? icon))
            {
                return $"Its icon {manifest.IconPath} is not in the zip.";
            }

            if (icon.Length > MaxIconBytes)
            {
                return "Its icon is larger than 1 MB.";
            }
        }

        if (manifest.Fingerprint is not { Length: 64 } || !manifest.Fingerprint.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
        {
            return "Its fingerprint must be 64 lower case hex characters.";
        }

        if (manifest.FileCount < 1)
        {
            return "Its file count must be at least 1.";
        }

        return null;
    }

    /// <summary>The fingerprint of the entries under the tool folders, by the H-01 section 6 rule, as P9 computes it on disk.</summary>
    private static (string Fingerprint, int Count, string? Problem) ZipFingerprint(string fullPath, PackageManifest manifest)
    {
        string[] toolFolders = manifest.ToolFolders.Select(Slashes).ToArray();
        var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using (ZipArchive zip = ZipFile.OpenRead(fullPath))
        {
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith('/') || !name.StartsWith(PackageManifest.ToolPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                if (EntryProblem(entry.FullName, entry.ExternalAttributes) is string why)
                {
                    return (string.Empty, 0, $"{entry.FullName} {why}");
                }

                string inside = name[PackageManifest.ToolPrefix.Length..];
                foreach (string folder in toolFolders)
                {
                    if (!inside.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // The folder part as the manifest gives it, the rest as packed: the same text P9 builds on disk.
                    string relative = folder + inside[folder.Length..];
                    if (!ToolFingerprint.IsSkipped(relative) && !lines.ContainsKey(relative))
                    {
                        lines.Add(relative, HashEntry(entry) + "  " + relative + "\n");
                    }

                    break;
                }
            }
        }

        string computed = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines.Values)))).ToLowerInvariant();
        return (computed, lines.Count, null);
    }

    private static string HashEntry(ZipArchiveEntry entry)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using Stream stream = entry.Open();
        byte[] buffer = new byte[81920];
        long read = 0;
        int got;
        while ((got = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            read += got;
            if (read > entry.Length)
            {
                throw new InvalidDataException($"{entry.FullName} unpacks to more than its zip directory says.");
            }

            hash.AppendData(buffer, 0, got);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static byte[] ReadAll(ZipArchiveEntry entry)
    {
        using Stream stream = entry.Open();
        using var into = new MemoryStream();
        byte[] buffer = new byte[81920];
        int got;
        while ((got = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            into.Write(buffer, 0, got);
            if (into.Length > entry.Length)
            {
                throw new InvalidDataException($"{entry.FullName} unpacks to more than its zip directory says.");
            }
        }

        return into.ToArray();
    }

    private static string Slashes(string path)
    {
        return path.Replace('\\', '/');
    }

    private static string SizeText(long bytes)
    {
        return bytes >= 1024 * 1024
            ? (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB"
            : (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
    }

    /// <summary>The card as it is being filled in by one reading. Lives only inside the reader.</summary>
    private sealed class Sheet
    {
        private readonly PackageCheckResult[] _checks;

        public Sheet(string id, string fileName, string fullPath)
        {
            Id = id;
            FileName = fileName;
            FullPath = fullPath;
            _checks = Enum.GetValues<PackageCheck>().Select(c => new PackageCheckResult(c, PackageCheckState.NotRun, null, null)).ToArray();
        }

        private Sheet(PackageCard card)
            : this(card.Id, card.FileName, card.FullPath)
        {
            Size = card.SizeBytes;
            Name = card.Name;
            Kind = card.Kind;
            PackageVersion = card.PackageVersion;
            PackageFingerprint = card.PackageFingerprint;
            InstalledVersion = card.InstalledVersion;
            InstalledFingerprint = card.InstalledFingerprint;
            IconData = card.IconData;
            Card = card.Card;
            Needs = card.Needs;
            card.Checks.ToArray().CopyTo(_checks, 0);
        }

        public string Id { get; }

        public string FileName { get; }

        public string FullPath { get; }

        public long Size { get; set; }

        public string? Name { get; set; }

        public PackageKind? Kind { get; set; }

        public string? PackageVersion { get; set; }

        public string? PackageFingerprint { get; set; }

        public string? InstalledVersion { get; set; }

        public string? InstalledFingerprint { get; set; }

        public string? IconData { get; set; }

        public PackageCardText? Card { get; set; }

        public IReadOnlyList<PreflightResult>? Needs { get; set; }

        public bool CanApply { get; set; }

        public ToolMessage? Problem { get; set; }

        public static Sheet From(PackageCard card) => new(card);

        public void Set(PackageCheck check, PackageCheckState state, ToolMessage? problem, string? detail)
        {
            _checks[(int)check] = new PackageCheckResult(check, state, problem, detail);
        }

        public void Pass(PackageCheck check, string? detail)
        {
            Set(check, PackageCheckState.Passed, null, detail);
        }

        public PackageReading Fail(PackageCheck check, string reason, string next)
        {
            var problem = new ToolMessage(Name ?? FileName, "refused at " + Label(check), reason, next + " Nothing was changed.");
            Set(check, PackageCheckState.Failed, problem, null);
            Problem = problem;
            CanApply = false;
            return Reading(null, null, null);
        }

        public PackageReading Fail(PackageCheck check, string reason, string next, PackageReading reading)
        {
            Fail(check, reason, next);
            return Reading(reading.Manifest, reading.Item, reading.HakiDesktop);
        }

        public PackageReading Reading(PackageManifest? manifest, PayloadItem? item, string? root)
        {
            var card = new PackageCard(Id, FileName, FullPath, Size, Name, Kind, PackageVersion, PackageFingerprint, InstalledVersion,
                InstalledFingerprint, IconData, Card, _checks.ToArray(), Needs, CanApply, Problem);
            return new PackageReading(card, manifest, item, root);
        }

        private static string Label(PackageCheck check)
        {
            return check switch
            {
                PackageCheck.Size => "size",
                PackageCheck.Zip => "zip",
                PackageCheck.Entries => "entries",
                PackageCheck.Manifest => "manifest",
                PackageCheck.Reserved => "reserved",
                PackageCheck.Needs => "needs",
                PackageCheck.Fingerprint => "fingerprint",
                _ => "guards",
            };
        }
    }
}
