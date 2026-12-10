using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Haki.Contracts;

namespace Haki.Powered;

/// <summary>
/// Computes a tool's fingerprint and compares it to the manifest. Process P6.
/// The rule (H-01 section 6): hash every file in the tool folders, skipping bin, obj, __pycache__,
/// .pytest_cache and *.log; write "sha256  relative/path" per file, lower case hex, forward slashes;
/// sort the lines by path, ordinal; the SHA-256 of that UTF-8 text, lower case hex, is the fingerprint.
/// Links (reparse points) are not followed or hashed, so a link cannot pull outside files in.
/// From 1.2 it also has Installer 1.4's Compute, copied line for line, and IsSkipped is public, for the package reader
/// and runner (P32, P34); both follow this same rule, so a package's fingerprint equals Haki's own check (D8B1).
/// </summary>
public sealed class ToolFingerprint
{
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        "__pycache__",
        ".pytest_cache",
    };

    private static readonly EnumerationOptions Walk = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = false,
        ReturnSpecialDirectories = false,
    };

    /// <summary>Runs the check off the window's thread.</summary>
    public Task<FingerprintResult> CheckAsync(ToolEntry tool, string root)
    {
        return Task.Run(() => Check(tool, root));
    }

    /// <summary>Computes and compares. Never throws for missing or unreadable files; says so in the result.</summary>
    public static FingerprintResult Check(ToolEntry tool, string root)
    {
        string program = Path.GetFullPath(Path.Combine(root, tool.ProgramPath));
        if (!File.Exists(program))
        {
            return new FingerprintResult(
                FingerprintResult.State.Missing,
                null,
                $"The program {tool.ProgramPath} is not in {root}.");
        }

        var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
        try
        {
            foreach (string folder in tool.ToolFolders)
            {
                string full = Path.GetFullPath(Path.Combine(root, folder));
                if (!Directory.Exists(full))
                {
                    return new FingerprintResult(
                        FingerprintResult.State.Missing,
                        null,
                        $"The folder {folder} is not in {root}.");
                }

                foreach (string file in Directory.EnumerateFiles(full, "*", Walk))
                {
                    string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                    if (!IsSkipped(relative) && !lines.ContainsKey(relative))
                    {
                        lines.Add(relative, HashFile(file) + "  " + relative + "\n");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new FingerprintResult(
                FingerprintResult.State.Missing,
                null,
                $"A file in the tool could not be read ({ex.Message}).");
        }

        string computed = Hex(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines.Values))));
        if (string.IsNullOrEmpty(tool.Fingerprint))
        {
            return new FingerprintResult(
                FingerprintResult.State.Mismatched,
                computed,
                "No reference fingerprint is in haki-tools.json yet.");
        }

        return computed.Equals(tool.Fingerprint, StringComparison.OrdinalIgnoreCase)
            ? new FingerprintResult(FingerprintResult.State.Matched, computed, string.Empty)
            : new FingerprintResult(
                FingerprintResult.State.Mismatched,
                computed,
                "The files differ from the sealed build.");
    }

    /// <summary>Computes the fingerprint. Returns the value and file count, or the tool message.</summary>
    public (string? Fingerprint, int FileCount, ToolMessage? Problem) Compute(string name, string root, IReadOnlyList<string> toolFolders)
    {
        var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
        try
        {
            foreach (string folder in toolFolders)
            {
                string full = Path.GetFullPath(Path.Combine(root, folder));
                if (!Directory.Exists(full))
                {
                    return (null, 0, new ToolMessage(name, "not registered", $"The folder {folder} is not in its install.", "Check its tool folders in payload.json."));
                }

                foreach (string file in Directory.EnumerateFiles(full, "*", Walk))
                {
                    string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                    if (!IsSkipped(relative) && !lines.ContainsKey(relative))
                    {
                        lines.Add(relative, HashFile(file) + "  " + relative + "\n");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, 0, new ToolMessage(name, "not registered", $"A file could not be read ({ex.Message}).", "Close anything using it, then install it again."));
        }

        string computed = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines.Values)))).ToLowerInvariant();
        return (computed, lines.Count, null);
    }

    /// <summary>True when a path relative to the tool's root is left out of the fingerprint: under bin, obj, __pycache__ or .pytest_cache, or ending .log.</summary>
    public static bool IsSkipped(string relative)
    {
        string[] parts = relative.Split('/');
        if (parts[^1].EndsWith(".log", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return parts.Take(parts.Length - 1).Any(SkippedFolders.Contains);
    }

    private static string HashFile(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Hex(SHA256.HashData(stream));
    }

    private static string Hex(byte[] hash)
    {
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
