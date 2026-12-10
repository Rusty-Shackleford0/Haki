using System;
using System.IO;
using System.IO.Compression;
using Haki.Contracts;

namespace Haki.Packages;

/// <summary>
/// Unpacks a checked tool package into Haki Desktop\Programs\.&lt;name&gt;.unpacking, entry by entry. Process P20
/// (D7-01 4.3, D7-02 D7B2, D7B3). Every entry name is checked again as it is written, and its full path must start
/// with the unpack folder plus a separator. No file is overwritten; no entry may unpack past its zip directory size.
/// It never renames the folder: the package runner (P21) does that once the fingerprint on disk matches. It deletes
/// nothing, not even its own folder on a failure; the runner moves that into Archive.
/// </summary>
public sealed class PackageUnpacker
{
    /// <summary>The unpack folder for a tool, inside Programs.</summary>
    public static string UnpackFolder(string programsFolder, string name)
    {
        return Path.Combine(programsFolder, "." + name + PackageUnpackingEnding);
    }

    /// <summary>The ending of every unpack folder name.</summary>
    public const string PackageUnpackingEnding = ".unpacking";

    /// <summary>
    /// Unpacks tool/ of the package. Returns the unpack folder whenever it was made, failed or not, and the tool
    /// message when held back. The folder must not exist yet; the runner moves any left from an earlier run first.
    /// </summary>
    public (string? Folder, ToolMessage? Problem) Unpack(string zipPath, PackageManifest manifest, string programsFolder)
    {
        string folder = UnpackFolder(programsFolder, manifest.Name);
        if (Directory.Exists(folder) || File.Exists(folder))
        {
            return (null, Held(manifest, $"{folder} is already there."));
        }

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, Held(manifest, $"Its unpack folder could not be made ({ex.Message})."));
        }

        string full = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        long total = 0;
        try
        {
            using ZipArchive zip = ZipFile.OpenRead(zipPath);
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string name = entry.FullName.Replace('\\', '/');
                if (name == PackageManifest.EntryName)
                {
                    continue;
                }

                string? why = PackageReader.EntryProblem(entry.FullName, entry.ExternalAttributes);
                if (why is not null)
                {
                    return (folder, Held(manifest, $"Its zip holds {entry.FullName}, which {why}"));
                }

                if (!name.StartsWith(PackageManifest.ToolPrefix, StringComparison.Ordinal))
                {
                    return (folder, Held(manifest, $"Its zip holds {entry.FullName}, which is outside tool/."));
                }

                string inside = name[PackageManifest.ToolPrefix.Length..];
                if (inside.Length == 0)
                {
                    continue;
                }

                string target = Path.GetFullPath(Path.Combine(full, inside.TrimEnd('/').Replace('/', '\\')));
                if (!target.StartsWith(full, StringComparison.OrdinalIgnoreCase))
                {
                    return (folder, Held(manifest, $"Its zip holds {entry.FullName}, which lands outside its unpack folder."));
                }

                if (inside.EndsWith('/'))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                total += entry.Length;
                if (total > PackageReader.MaxUnpackedBytes)
                {
                    return (folder, Held(manifest, "It unpacks to more than 4 GB."));
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Write(entry, target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            return (folder, Held(manifest, $"It could not be unpacked ({ex.Message})."));
        }

        if (!File.Exists(Path.Combine(folder, manifest.ProgramPath)))
        {
            return (folder, Held(manifest, $"Its zip has no {manifest.ProgramPath}."));
        }

        return (folder, null);
    }

    private static void Write(ZipArchiveEntry entry, string target)
    {
        using Stream source = entry.Open();
        using var to = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        byte[] buffer = new byte[81920];
        long written = 0;
        int got;
        while ((got = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            written += got;
            if (written > entry.Length)
            {
                throw new InvalidDataException($"{entry.FullName} unpacks to more than its zip directory says.");
            }

            to.Write(buffer, 0, got);
        }
    }

    private static ToolMessage Held(PackageManifest manifest, string reason)
    {
        return new ToolMessage(manifest.Name, "not installed", reason, "Make the package again with make-package.ps1, then drop it again.");
    }
}
