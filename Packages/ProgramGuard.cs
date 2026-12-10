using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Haki.Contracts;

namespace Haki.Packages;

/// <summary>
/// Holds back an item whose installed program is running. Process P7 (I-02 IR11). Compares by full path,
/// so a copy running from a working folder does not hold back the install. Never closes anything.
/// </summary>
public sealed class ProgramGuard
{
    /// <summary>Returns null when the program at exePath is not running, else the tool message.</summary>
    public ToolMessage? Check(string name, string exePath)
    {
        string target = Path.GetFullPath(exePath);
        Process[] found = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(target));
        try
        {
            foreach (Process process in found)
            {
                string? running = null;
                try
                {
                    running = process.MainModule?.FileName;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // Gone, or run by another account: not this user's copy in Haki Desktop.
                }

                if (running is not null && Path.GetFullPath(running).Equals(target, StringComparison.OrdinalIgnoreCase))
                {
                    return new ToolMessage(name, "held back", "It is running from Haki Desktop.", $"Close {name}, then press Install again.");
                }
            }
        }
        finally
        {
            foreach (Process process in found)
            {
                process.Dispose();
            }
        }

        return null;
    }
}
