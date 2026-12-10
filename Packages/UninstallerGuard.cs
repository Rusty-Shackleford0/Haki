using System.Diagnostics;
using Haki.Contracts;

namespace Haki.Packages;

/// <summary>
/// Holds every install back while Haki Uninstaller runs, payload or package. Process P23 (D7-01 3.1 check 8, D7-03 L4).
/// Matches HakiUninstaller.exe by name, wherever it runs from, so a copy started from its working folder holds the
/// install back too. Never closes anything. Reads only.
/// </summary>
public sealed class UninstallerGuard
{
    /// <summary>The Uninstaller's process name, HakiUninstaller.exe without its ending.</summary>
    public const string ProgramName = "HakiUninstaller";

    /// <summary>Returns null when Haki Uninstaller is not running, else the tool message for what is held back.</summary>
    public ToolMessage? Check(string what, string next)
    {
        Process[] found = Process.GetProcessesByName(ProgramName);
        try
        {
            return found.Length == 0
                ? null
                : new ToolMessage(what, "held back", "Haki Uninstaller is running, and nothing installs while it runs.", next);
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
