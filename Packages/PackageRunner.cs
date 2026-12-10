using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Haki.Contracts;
using Haki.Powered;

namespace Haki.Packages;

/// <summary>
/// Runs one package Apply, off the window's thread, in the order of D7-01 section 4. Process P21. Check again (P19 and
/// the package's own pre-flight run), archive the old copy, shortcut and registration by the archive name rule, unpack
/// (P20), fingerprint on disk (P9) and only then rename the unpack folder into place (D7B3), registration (P10),
/// shortcut (P11), and from Haki 1.2 the import into Haki in the same click (D8R6). Any step that fails stops the rest and puts back what was done: new things move into Archive, the
/// archived old ones move back (D7R4). Nothing is deleted. Writes only inside the Haki Desktop found by place (D7R3),
/// and one line per step to install-log.txt.
/// </summary>
public sealed class PackageRunner
{
    private const string RegistrationEnding = ".haki-tool.json";
    private const string ShortcutEnding = ".lnk";

    private readonly PackageReader _reader;
    private readonly PackageUnpacker _unpacker;
    private readonly ToolFingerprint _fingerprint;
    private readonly RegistrationWriter _registrations;
    private readonly ShortcutMaker _folder;
    private readonly PreflightChecker _preflight;
    private readonly Func<string, Task<ToolMessage?>> _import;
    private readonly string _logPath;
    private readonly object _gate = new();
    private PackageRun? _current;
    private List<PackageRunStep> _steps = new();

    /// <param name="preflight">The package's own pre-flight checker, not the payload one, so the Pre-flight card never changes (decision 5).</param>
    /// <param name="import">Haki's import of the registration just written, by its full path, with every H-01 11.2 check, on the window's thread; null when it registered, else why not (D8R6).</param>
    public PackageRunner(
        PackageReader reader,
        PackageUnpacker unpacker,
        ToolFingerprint fingerprint,
        RegistrationWriter registrations,
        ShortcutMaker folder,
        PreflightChecker preflight,
        Func<string, Task<ToolMessage?>> import,
        string logPath)
    {
        _reader = reader;
        _unpacker = unpacker;
        _fingerprint = fingerprint;
        _registrations = registrations;
        _folder = folder;
        _preflight = preflight;
        _import = import;
        _logPath = logPath;
    }

    /// <summary>Raised after every step change, from the Apply's own thread.</summary>
    public event Action? Changed;

    /// <summary>The run card of the current or last Apply; null before the first.</summary>
    public PackageRun? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>True while an Apply runs.</summary>
    public bool Running
    {
        get
        {
            lock (_gate)
            {
                return _current is { Running: true };
            }
        }
    }

    /// <summary>Starts an Apply for a reading whose card offers Apply. Returns false when it does not, or one is already running.</summary>
    public bool Start(PackageReading reading)
    {
        if (reading.Manifest is null || !reading.Card.CanApply || reading.Card.Kind is not (PackageKind.NewTool or PackageKind.Update))
        {
            return false;
        }

        lock (_gate)
        {
            if (_current is { Running: true })
            {
                return false;
            }

            _steps = Enum.GetValues<PackageRunStepKind>().Select(k => new PackageRunStep(k, PackageRunStepState.Waiting, null, null)).ToList();
            _current = new PackageRun(reading.Manifest.Name, reading.Card.Kind.Value, _steps.ToArray(), true, false, false, Array.Empty<string>());
        }

        Changed?.Invoke();
        _ = Task.Run(() => Apply(reading));
        return true;
    }

    private void Apply(PackageReading shown)
    {
        string name = shown.Manifest!.Name;
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        var archived = new List<(string Original, string Archived)>();
        var made = new List<string>();
        var changed = new List<string>();
        string? archiveFolder = null;
        PackageRunStepKind step = PackageRunStepKind.CheckAgain;
        Log(name, "Apply", "started", shown.Card.FullPath);
        try
        {
            // 1. Every check again, on the file as it is now (D7R2).
            Set(step, PackageRunStepState.Running, null, null);
            PackageReading again = _reader.Open(shown.Card.FullPath);
            if (again.Item is not null && again.Card.Checks[(int)PackageCheck.Needs].State == PackageCheckState.Running)
            {
                if (!_preflight.RunAsync(new[] { again.Item }).GetAwaiter().GetResult())
                {
                    Fail(step, new ToolMessage(name, "not applied", "Its pre-flight checks were already running.", "Wait for them, then press Apply again."), archived, made, changed, archiveFolder);
                    return;
                }

                again = _reader.Finish(again, _preflight.Results ?? Array.Empty<PreflightResult>());
            }

            if (!again.Card.CanApply || again.Manifest is null || again.Item is null || again.HakiDesktop is null)
            {
                Fail(step, again.Card.Problem ?? new ToolMessage(name, "not applied", "It did not pass its checks again.", "Drop the package again."), archived, made, changed, archiveFolder);
                return;
            }

            if (again.Card.PackageFingerprint != shown.Card.PackageFingerprint || again.Card.Kind != shown.Card.Kind || again.Manifest.Name != name)
            {
                Fail(step, new ToolMessage(name, "not applied", "The package or Haki Desktop changed since its card was shown.", "Drop the package again."), archived, made, changed, archiveFolder);
                return;
            }

            PackageManifest manifest = again.Manifest;
            string root = again.HakiDesktop;
            string programs = ShortcutMaker.Programs(root);
            string registrations = ShortcutMaker.Registrations(root);
            archiveFolder = ShortcutMaker.Archive(root);
            string installed = Path.Combine(programs, name);
            string shortcut = Path.Combine(root, name + ShortcutEnding);
            string registration = Path.Combine(registrations, name + RegistrationEnding);
            Set(step, PackageRunStepState.Done, "every check passed", null);

            // 2. Archive the old copy, its shortcut and its registration, whichever are there (D6R6, DR3).
            step = PackageRunStepKind.Archive;
            Set(step, PackageRunStepState.Running, null, null);
            Directory.CreateDirectory(archiveFolder);
            foreach (string old in new[] { installed, shortcut, registration })
            {
                bool isFolder = Directory.Exists(old);
                if (!isFolder && !File.Exists(old))
                {
                    continue;
                }

                string to = FreeArchiveName(archiveFolder, Path.GetFileName(old), stamp, isFolder);
                Move(old, to, isFolder);
                archived.Add((old, to));
                changed.Add($"{Path.GetFileName(old)} archived as Archive\\{Path.GetFileName(to)}");
            }

            Set(step, archived.Count == 0 ? PackageRunStepState.Skipped : PackageRunStepState.Done,
                archived.Count == 0 ? "nothing to archive" : string.Join("; ", archived.Select(a => "Archive\\" + Path.GetFileName(a.Archived))), null);

            // 3. Unpack into Programs\.<name>.unpacking; a folder left by an earlier run goes to Archive first.
            step = PackageRunStepKind.Unpack;
            Set(step, PackageRunStepState.Running, null, null);
            string leftover = PackageUnpacker.UnpackFolder(programs, name);
            if (Directory.Exists(leftover))
            {
                string to = FreeArchiveName(archiveFolder, Path.GetFileName(leftover).TrimStart('.'), stamp, true);
                Directory.Move(leftover, to);
                changed.Add($"an unpack folder left by an earlier Apply moved to Archive\\{Path.GetFileName(to)}");
            }

            var (unpacked, unpackProblem) = _unpacker.Unpack(shown.Card.FullPath, manifest, programs);
            if (unpacked is not null)
            {
                made.Add(unpacked);
            }

            if (unpackProblem is not null)
            {
                Fail(step, unpackProblem, archived, made, changed, archiveFolder);
                return;
            }

            Set(step, PackageRunStepState.Done, "Programs\\" + Path.GetFileName(unpacked!), null);

            // 4. Fingerprint on disk; only a match is renamed into place (D7R5, D7B3).
            step = PackageRunStepKind.Fingerprint;
            Set(step, PackageRunStepState.Running, null, null);
            var (fingerprint, count, printProblem) = _fingerprint.Compute(name, unpacked!, manifest.ToolFolders);
            if (fingerprint is null)
            {
                Fail(step, printProblem ?? new ToolMessage(name, "not installed", "Its files could not be fingerprinted.", "Drop the package again."), archived, made, changed, archiveFolder);
                return;
            }

            if (fingerprint != manifest.Fingerprint || count != manifest.FileCount)
            {
                Fail(step, new ToolMessage(name, "not installed", $"Its unpacked files fingerprint as {fingerprint} ({count.ToString(CultureInfo.InvariantCulture)} files), and its manifest says {manifest.Fingerprint} ({manifest.FileCount.ToString(CultureInfo.InvariantCulture)} files).", "Make the package again with make-package.ps1."), archived, made, changed, archiveFolder);
                return;
            }

            Directory.Move(unpacked!, installed);
            made[made.IndexOf(unpacked!)] = installed;
            Set(step, PackageRunStepState.Done, fingerprint, null);

            // 5. Registration, by the installer's own writer.
            step = PackageRunStepKind.Registration;
            Set(step, PackageRunStepState.Running, null, null);
            var (written, writeProblem) = _registrations.Write(again.Item, installed, fingerprint, count, registrations);
            if (written is not null)
            {
                made.Add(written);
            }

            if (writeProblem is not null)
            {
                Fail(step, writeProblem, archived, made, changed, archiveFolder);
                return;
            }

            Set(step, PackageRunStepState.Done, "Registrations\\" + Path.GetFileName(written!), null);

            // 6. Shortcut at the top of Haki Desktop, by the installer's own maker.
            step = PackageRunStepKind.Shortcut;
            Set(step, PackageRunStepState.Running, null, null);
            string? icon = manifest.IconPath is null ? null : Path.Combine(installed, manifest.IconPath);
            ToolMessage? linkProblem = _folder.AddShortcut(root, name, Path.Combine(installed, manifest.ProgramPath), icon);
            if (File.Exists(shortcut))
            {
                made.Add(shortcut);
            }

            if (linkProblem is not null)
            {
                Fail(step, linkProblem, archived, made, changed, archiveFolder);
                return;
            }

            Set(step, PackageRunStepState.Done, name + ShortcutEnding, null);

            // 7. Import into Haki in the same click, every H-01 11.2 check, so the tool shows Matched (D8R6).
            step = PackageRunStepKind.Import;
            Set(step, PackageRunStepState.Running, null, null);
            ToolMessage? importProblem = _import(written!).GetAwaiter().GetResult();
            if (importProblem is not null)
            {
                Fail(step, importProblem, archived, made, changed, archiveFolder);
                return;
            }

            Set(step, PackageRunStepState.Done, "Matched in Haki", null);
            changed.Add($"Programs\\{name} installed, fingerprint {fingerprint}");
            changed.Add($"Registrations\\{name}{RegistrationEnding} written");
            changed.Add($"{name}{ShortcutEnding} made at the top of Haki Desktop");
            changed.Add($"{name} imported into Haki, Matched");
            Finish(true, changed);
        }
        catch (Exception ex)
        {
            Fail(step, new ToolMessage(name, "not applied", $"It stopped ({ex.Message}).", "Read install-log.txt, then drop the package again."), archived, made, changed, archiveFolder);
        }
    }

    /// <summary>Marks the step failed, puts back what was done, and finishes the run.</summary>
    private void Fail(PackageRunStepKind failed, ToolMessage problem, List<(string Original, string Archived)> archived, List<string> made, List<string> changed, string? archiveFolder)
    {
        Set(failed, PackageRunStepState.Failed, null, problem);
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);

        // New things first, last made first, into Archive: nothing is deleted (D7R4).
        for (int i = made.Count - 1; i >= 0 && archiveFolder is not null; i--)
        {
            string thing = made[i];
            bool isFolder = Directory.Exists(thing);
            if (!isFolder && !File.Exists(thing))
            {
                continue;
            }

            try
            {
                string to = FreeArchiveName(archiveFolder, Path.GetFileName(thing).TrimStart('.'), stamp, isFolder);
                Move(thing, to, isFolder);
                changed.Add($"the new {Path.GetFileName(thing)} moved to Archive\\{Path.GetFileName(to)}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                changed.Add($"the new {thing} could not be moved to Archive ({ex.Message})");
            }
        }

        // Then the archived old copy, shortcut and registration back where they were.
        for (int i = archived.Count - 1; i >= 0; i--)
        {
            var (original, kept) = archived[i];
            bool isFolder = Directory.Exists(kept);
            try
            {
                Move(kept, original, isFolder);
                changed.Add($"{Path.GetFileName(original)} put back from Archive");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                changed.Add($"{Path.GetFileName(original)} could not be put back; it is in Archive as {Path.GetFileName(kept)} ({ex.Message})");
            }
        }

        lock (_gate)
        {
            for (int i = 0; i < _steps.Count; i++)
            {
                if (_steps[i].Kind != PackageRunStepKind.CheckAgain && _steps[i].State == PackageRunStepState.Done)
                {
                    _steps[i] = _steps[i] with { State = PackageRunStepState.Undone };
                }
            }
        }

        if (changed.Count == 0)
        {
            changed.Add("nothing on disk changed");
        }

        Finish(false, changed);
    }

    private void Finish(bool succeeded, List<string> changed)
    {
        PackageRun run;
        lock (_gate)
        {
            run = _current! with { Steps = _steps.ToArray(), Running = false, Done = true, Succeeded = succeeded, Changed = changed.ToArray() };
            _current = run;
        }

        Log(run.Name, "Apply", succeeded ? "finished" : "not applied", string.Join("; ", changed));
        Changed?.Invoke();
    }

    private void Set(PackageRunStepKind kind, PackageRunStepState state, string? detail, ToolMessage? problem)
    {
        string name;
        lock (_gate)
        {
            int index = _steps.FindIndex(s => s.Kind == kind);
            _steps[index] = new PackageRunStep(kind, state, detail, problem);
            _current = _current! with { Steps = _steps.ToArray() };
            name = _current.Name;
        }

        Log(name, kind.ToString(), state.ToString(), problem is null ? detail ?? string.Empty : $"{problem.What}: {problem.State}. {problem.Reason} Next: {problem.Next}");
        Changed?.Invoke();
    }

    /// <summary>
    /// The archive name rule: a folder as "&lt;name&gt; yyyyMMdd-HHmm", a file with the stamp before its ending
    /// ("Quill ++ 20261118-0300.lnk", decision 2), then " 2", " 3" and on while the name is taken.
    /// </summary>
    private static string FreeArchiveName(string archiveFolder, string name, string stamp, bool isFolder)
    {
        string ending = string.Empty;
        string stem = name;
        if (!isFolder)
        {
            ending = name.EndsWith(RegistrationEnding, StringComparison.OrdinalIgnoreCase) ? RegistrationEnding : Path.GetExtension(name);
            stem = name[..^ending.Length];
        }

        string candidate = Path.Combine(archiveFolder, stem + " " + stamp + ending);
        for (int n = 2; Directory.Exists(candidate) || File.Exists(candidate); n++)
        {
            candidate = Path.Combine(archiveFolder, stem + " " + stamp + " " + n.ToString(CultureInfo.InvariantCulture) + ending);
        }

        return candidate;
    }

    private static void Move(string from, string to, bool isFolder)
    {
        if (isFolder)
        {
            Directory.Move(from, to);
        }
        else
        {
            File.Move(from, to);
        }
    }

    private void Log(string name, string what, string state, string detail)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
            string line = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture) + "  Package " + name + "  " + what + "  " + state + (detail.Length > 0 ? "  " + detail : string.Empty) + "\r\n";
            lock (_gate)
            {
                File.AppendAllText(_logPath, line, new UTF8Encoding(false));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The run card still shows every step; the log is a copy.
        }
    }
}
