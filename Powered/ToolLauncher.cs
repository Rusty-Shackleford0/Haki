using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Haki.Contracts;

namespace Haki.Powered;

/// <summary>
/// Starts a Haki Powered tool after its fingerprint matches. Process P7.
/// Haki stays open and the browse view is not touched (H-02 R3). Haki passes the tool nothing:
/// no arguments, no settings, no messages.
/// </summary>
public sealed class ToolLauncher
{
    private readonly ToolFingerprint _fingerprint;

    public ToolLauncher(ToolFingerprint fingerprint)
    {
        _fingerprint = fingerprint;
    }

    /// <summary>
    /// Checks, then starts. Returns the check result, and a tool message when the tool did not start.
    /// </summary>
    public async Task<(FingerprintResult Check, ToolMessage? Problem)> LaunchAsync(ToolEntry tool, string root)
    {
        FingerprintResult check = await _fingerprint.CheckAsync(tool, root);
        if (check.Outcome != FingerprintResult.State.Matched)
        {
            // The trusted value comes from the operator's own run of haki-fingerprint.ps1 (H-02 R2), never from Haki.
            string next = check.Computed is null
                ? "Check the tool's folder in Settings, Haki Powered."
                : tool.Source == ToolSource.Registered
                    ? "If this is the build you meant, run haki-fingerprint.ps1 -Register for it and import the new file in Settings, Haki Powered."
                    : "If this is the build you sealed, run haki-fingerprint.ps1 and put the value it prints in haki-tools.json.";
            return (check, new ToolMessage(tool.Name, "not started", check.Reason, next));
        }

        string rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string program = Path.GetFullPath(Path.Combine(root, tool.ProgramPath));
        if (!program.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
        {
            return (check, new ToolMessage(
                tool.Name,
                "not started",
                "Its program path leads outside its root folder.",
                tool.Source == ToolSource.Registered ? "Fix programPath with haki-fingerprint.ps1 -Register and import again." : "Fix programPath in haki-tools.json."));
        }

        try
        {
            var start = new ProcessStartInfo(program)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(program) ?? rootFull,
            };
            using Process? started = Process.Start(start);
            if (started is null)
            {
                return (check, new ToolMessage(tool.Name, "not started", "Windows did not start the program.", "Try again, or start it from its own folder."));
            }

            return (check, null);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return (check, new ToolMessage(
                tool.Name,
                "not started",
                $"Windows could not start it ({ex.Message}).",
                "Try starting it from its own folder to see the error there."));
        }
    }
}
