using System.Diagnostics;
using Haki.Contracts;

namespace Haki.Packages;

/// <summary>
/// Holds every package Apply in Haki back while Haki Suite Installer runs. Process P36 (D8-01 2 check 8, open item 3).
/// Matches HakiInstaller.exe by name, wherever it runs from, so a copy started from its working folder holds the
/// Apply back too. Never closes anything. Reads only. Made from UninstallerGuard with the program name changed (D8B1).
/// </summary>
public sealed class InstallerGuard
{
    /// <summary>The installer's process name, HakiInstaller.exe without its ending.</summary>
    public const string ProgramName = "HakiInstaller";

    /// <summary>Returns null when Haki Suite Installer is not running, else the tool message for what is held back.</summary>
    public ToolMessage? Check(string what, string next)
    {
        Process[] found = Process.GetProcessesByName(ProgramName);
        try
        {
            return found.Length == 0
                ? null
                : new ToolMessage(what, "held back", "Haki Suite Installer is running, and Haki installs nothing while it runs.", next);
        }
        finally
        {
            foreach (Process process in found)
            {
                process.Dispose();
            }
        }
    }
}
