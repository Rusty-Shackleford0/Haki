using System;
using System.IO;
using System.Runtime.InteropServices;
using Haki.Contracts;
using Microsoft.CSharp.RuntimeBinder;

namespace Haki.Packages;

/// <summary>
/// The Programs, Registrations and Archive folder names and the one shortcut a package Apply makes at the top of Haki
/// Desktop. Owned by the package runner (P34), shared with the package reader (P32). Every member is copied byte for
/// byte from Installer 1.4's DesktopFolderMaker (P11); its folder icon, desktop.ini and Desktop link parts are left out,
/// because Haki writes only what D8-01 section 3 lists (D8R3).
/// </summary>
public sealed class ShortcutMaker
{
    /// <summary>The Programs folder inside the root.</summary>
    public static string Programs(string root) => Path.Combine(root, "Programs");

    /// <summary>The Registrations folder inside the root.</summary>
    public static string Registrations(string root) => Path.Combine(root, "Registrations");

    /// <summary>The Archive folder inside the root.</summary>
    public static string Archive(string root) => Path.Combine(root, "Archive");

    /// <summary>Adds or replaces one shortcut at the top of the folder. Returns null or the tool message.</summary>
    public ToolMessage? AddShortcut(string root, string name, string exePath, string? iconPath)
    {
        string icon = iconPath is not null && File.Exists(iconPath) ? iconPath : exePath;
        return MakeLink(Path.Combine(root, name + ".lnk"), name, exePath, Path.GetDirectoryName(exePath)!, icon);
    }

    private static ToolMessage? MakeLink(string link, string name, string target, string workingFolder, string iconFile)
    {
        string exePath = target;
        object? shell = null;
        object? shortcut = null;
        try
        {
            Type? type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null)
            {
                return new ToolMessage(name, "installed, no shortcut", "Windows Script Host is not available.", $"Open it from {exePath}.");
            }

            MakeWritable(link);
            shell = Activator.CreateInstance(type);
            dynamic host = shell!;
            dynamic made = host.CreateShortcut(link);
            shortcut = made;
            made.TargetPath = target;
            made.WorkingDirectory = workingFolder;
            made.IconLocation = iconFile + ",0";
            made.Description = name;
            made.Save();
            return null;
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or InvalidCastException or RuntimeBinderException)
        {
            return new ToolMessage(name, "installed, no shortcut", $"Its shortcut could not be made ({ex.Message}).", $"Open it from {exePath}.");
        }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut))
            {
                Marshal.FinalReleaseComObject(shortcut);
            }

            if (shell is not null && Marshal.IsComObject(shell))
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    private static void MakeWritable(string path)
    {
        if (File.Exists(path))
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }
}
