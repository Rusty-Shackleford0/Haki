using System;
using System.IO;
using Haki.Contracts;

namespace Haki.Packages;

/// <summary>
/// Finds, by place, the Haki Desktop that Haki runs from, and answers whether Haki may write in it (D8-01 section 2 and
/// section 3, D8R3). Owned by the package runner (P34), shared with the package reader (P32), which asks it in place of
/// Installer 1.4's InstallRootGuard, and the DINKTv video library (P38). Found only when Haki.exe runs from
/// Haki Desktop\Programs\Haki Suite 1.0\app and Haki Desktop holds Programs and Registrations. Run from any other
/// folder, such as its working folder, nothing is found and every Apply is held back with the reason. Reads only.
/// </summary>
public sealed class HakiDesktopPlace
{
    /// <summary>The folder Haki.exe runs from inside its install folder.</summary>
    public const string AppFolder = "app";

    /// <param name="exeFolder">The folder Haki.exe runs from, normally AppContext.BaseDirectory.</param>
    public HakiDesktopPlace(string exeFolder)
    {
        ExeFolder = Path.GetFullPath(exeFolder).TrimEnd(Path.DirectorySeparatorChar);
        Found = Find(ExeFolder);
    }

    /// <summary>Full path of the folder Haki.exe runs from.</summary>
    public string ExeFolder { get; }

    /// <summary>Full path of the Haki Desktop found by place, or null when Haki does not run from one.</summary>
    public string? Found { get; }

    /// <summary>The root the package reader asks about: the Haki Desktop found, or empty when none was.</summary>
    public string CurrentRoot => Found ?? string.Empty;

    /// <summary>Returns null when Haki may write in this root, else why not. The root must be the Haki Desktop found by place.</summary>
    public ToolMessage? Check(string root)
    {
        if (Found is null)
        {
            return new ToolMessage(
                "Haki Desktop",
                "Apply held back",
                $"Haki runs from {ExeFolder}, not from Haki Desktop\\Programs\\{PackageReader.HakiFolder}\\{AppFolder}, so it writes nothing.",
                "Open Haki from its shortcut in Haki Desktop and drop the package again, or drop it on Installer 1.4.");
        }

        string full;
        try
        {
            full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new ToolMessage("Haki Desktop", "Apply held back", $"{root} is not a usable path.", "Drop the package again.");
        }

        if (!full.Equals(Found, StringComparison.OrdinalIgnoreCase))
        {
            return new ToolMessage("Haki Desktop", "Apply held back", $"Haki writes only in {Found}, the Haki Desktop it runs from.", "Drop the package again.");
        }

        if (new DirectoryInfo(Found).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return new ToolMessage("Haki Desktop", "Apply held back", $"{Found} is a link to another place.", "Open Haki from a Haki Desktop that is a real folder.");
        }

        return null;
    }

    private static string? Find(string exeFolder)
    {
        var app = new DirectoryInfo(exeFolder);
        DirectoryInfo? install = app.Parent;
        DirectoryInfo? programs = install?.Parent;
        DirectoryInfo? desktop = programs?.Parent;
        if (!app.Name.Equals(AppFolder, StringComparison.OrdinalIgnoreCase)
            || install is null
            || !install.Name.Equals(PackageReader.HakiFolder, StringComparison.OrdinalIgnoreCase)
            || programs is null
            || !programs.Name.Equals("Programs", StringComparison.OrdinalIgnoreCase)
            || desktop is null)
        {
            return null;
        }

        return Directory.Exists(ShortcutMaker.Programs(desktop.FullName)) && Directory.Exists(ShortcutMaker.Registrations(desktop.FullName))
            ? desktop.FullName.TrimEnd(Path.DirectorySeparatorChar)
            : null;
    }
}
