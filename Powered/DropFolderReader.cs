using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Haki.Contracts;

namespace Haki.Powered;

/// <summary>
/// Finds the drop folders and reads the two file kinds from them. Process P30 (D6-01 6.2, H-02 R22 amended).
/// Haki reads "*.haki-tool.json" and "*.haki-remove.json" from the top of each drop folder, at start, on Check for new
/// and when the Haki Powered tab opens, and from nowhere else. Never watched in the background. Nothing is written into
/// a drop folder, and no folder inside Haki Desktop\Archive is ever read (D6-01 L6).
/// The install drop folder is found by place from app\Haki.exe: three folders up is Haki Desktop. The working folder is
/// found by place from bin\&lt;config&gt;\&lt;framework&gt;: three folders up, when it holds Haki.csproj (operator 00:53, F2 (a)).
/// </summary>
public sealed class DropFolderReader
{
    /// <summary>Largest file read (operator 00:53).</summary>
    public const long MaxFileBytes = 25L * 1024 * 1024;

    /// <summary>The ending of a registration file.</summary>
    public const string RegistrationEnding = ".haki-tool.json";

    /// <summary>The ending of a removal note.</summary>
    public const string NoteEnding = ".haki-remove.json";

    private static readonly EnumerationOptions TopOnly = new()
    {
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
    };

    /// <param name="exeFolder">The folder Haki.exe runs from, normally AppContext.BaseDirectory.</param>
    public DropFolderReader(string exeFolder)
    {
        var exe = new DirectoryInfo(Path.GetFullPath(exeFolder));
        InstallDropFolder = FindInstallDropFolder(exe);
        WorkingFolder = FindWorkingFolder(exe);

        var defaults = new List<string>();
        if (InstallDropFolder is not null)
        {
            defaults.Add(InstallDropFolder);
        }

        if (WorkingFolder is not null && Directory.Exists(Path.Combine(WorkingFolder, "Registrations")))
        {
            defaults.Add(Path.Combine(WorkingFolder, "Registrations"));
        }

        DefaultFolders = defaults;
    }

    /// <summary>Haki Desktop\Registrations when Haki runs from Programs\&lt;install folder&gt;\app, otherwise null.</summary>
    public string? InstallDropFolder { get; }

    /// <summary>The working folder when Haki runs from its bin folder and the folder holds Haki.csproj, otherwise null. Also kept out of tool roots (check 7).</summary>
    public string? WorkingFolder { get; }

    /// <summary>The drop folders found by place, used while HakiSettings.DropFolders is null.</summary>
    public IReadOnlyList<string> DefaultFolders { get; }

    /// <summary>The drop folders in use: the operator's list from Settings, or the ones found by place.</summary>
    public IReadOnlyList<string> FoldersFor(HakiSettings settings)
    {
        return settings.DropFolders ?? DefaultFolders;
    }

    /// <summary>Why a folder cannot be a drop folder, or null when it can.</summary>
    public static string? FolderProblem(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
        {
            return "A drop folder must be a full path, for example C:\\Users\\JohnP\\Desktop\\Haki Desktop\\Registrations.";
        }

        return IsInArchive(Path.GetFullPath(folder))
            ? "Haki Desktop\\Archive holds archived files under stamped names and is never read."
            : null;
    }

    /// <summary>
    /// Reads every drop folder in use, top level only, in name order. A file larger than 25 MB or that cannot be read is
    /// listed with its reason and no text. A drop folder that is missing or not allowed is left out with a tool message.
    /// </summary>
    public (IReadOnlyList<FoundFile> Files, IReadOnlyList<ToolMessage> Problems) Read(HakiSettings settings)
    {
        var files = new List<FoundFile>();
        var problems = new List<ToolMessage>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string given in FoldersFor(settings))
        {
            string? problem = FolderProblem(given);
            if (problem is not null)
            {
                problems.Add(new ToolMessage(given, "not read", problem, "Change the drop folders in Settings, Haki Powered."));
                continue;
            }

            string folder = Path.GetFullPath(given).TrimEnd(Path.DirectorySeparatorChar);
            if (!seen.Add(folder))
            {
                continue;
            }

            if (!Directory.Exists(folder))
            {
                problems.Add(new ToolMessage(folder, "not read", "The drop folder is not on this machine.", "Change the drop folders in Settings, Haki Powered."));
                continue;
            }

            try
            {
                foreach (string path in Directory.EnumerateFiles(folder, "*.json", TopOnly).OrderBy(file => Path.GetFileName(file), StringComparer.OrdinalIgnoreCase))
                {
                    FoundFile? found = ReadOne(folder, path);
                    if (found is not null)
                    {
                        files.Add(found);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add(new ToolMessage(folder, "not read", $"The drop folder could not be listed ({ex.Message}).", "Check the folder, then Check for new."));
            }
        }

        return (files, problems);
    }

    private static FoundFile? ReadOne(string folder, string path)
    {
        string name = Path.GetFileName(path);
        FoundFileKind kind;
        string ending;
        if (name.EndsWith(RegistrationEnding, StringComparison.OrdinalIgnoreCase))
        {
            kind = FoundFileKind.Registration;
            ending = RegistrationEnding;
        }
        else if (name.EndsWith(NoteEnding, StringComparison.OrdinalIgnoreCase))
        {
            kind = FoundFileKind.RemovalNote;
            ending = NoteEnding;
        }
        else
        {
            return null;
        }

        string stem = name[..^ending.Length];
        if (stem.Length == 0)
        {
            return null;
        }

        var info = new FileInfo(path);
        DateTimeOffset written = info.LastWriteTime;
        if (info.Length > MaxFileBytes)
        {
            return new FoundFile(path, folder, name, stem, kind, written, null, "The file is larger than 25 MB.");
        }

        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader reader = new(stream, Encoding.UTF8, true);
            return new FoundFile(path, folder, name, stem, kind, written, reader.ReadToEnd(), string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new FoundFile(path, folder, name, stem, kind, written, null, $"The file could not be read ({ex.Message}).");
        }
    }

    private static string? FindInstallDropFolder(DirectoryInfo exe)
    {
        DirectoryInfo? programs = exe.Parent?.Parent;
        DirectoryInfo? desktop = programs?.Parent;
        if (!exe.Name.Equals("app", StringComparison.OrdinalIgnoreCase)
            || programs is null
            || desktop is null
            || !programs.Name.Equals("Programs", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string registrations = Path.Combine(desktop.FullName, "Registrations");
        return Directory.Exists(Path.Combine(desktop.FullName, "Programs")) && Directory.Exists(registrations) ? registrations : null;
    }

    private static string? FindWorkingFolder(DirectoryInfo exe)
    {
        DirectoryInfo? bin = exe.Parent?.Parent;
        DirectoryInfo? work = bin?.Parent;
        if (bin is null || work is null || !bin.Name.Equals("bin", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return File.Exists(Path.Combine(work.FullName, "Haki.csproj")) ? work.FullName.TrimEnd(Path.DirectorySeparatorChar) : null;
    }

    private static bool IsInArchive(string folder)
    {
        for (DirectoryInfo? at = new(folder); at is not null; at = at.Parent)
        {
            DirectoryInfo? desktop = at.Parent;
            if (desktop is not null
                && at.Name.Equals("Archive", StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(Path.Combine(desktop.FullName, "Programs"))
                && Directory.Exists(Path.Combine(desktop.FullName, "Registrations")))
            {
                return true;
            }
        }

        return false;
    }
}
