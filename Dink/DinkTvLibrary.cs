using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Haki.Contracts;
using Haki.Packages;

namespace Haki.Dink;

/// <summary>
/// The DINKTv video library. Process P38 (D8-01 4.2, 4.3, open item 5, D8R7, D8B9). Makes Haki Desktop\Dink TV once
/// when it is missing, the one DINKTv write (D8-01 section 3); after that only reads it: lists the files at its top by
/// name, size and date, at most 500, MP4 and WebM as playable and any other file as not playable with the reason.
/// The folder is flat (operator 04:58). Videos reach the page only through the read only dinktv.local host mapping of
/// this folder, streamed, never copied or loaded whole. Haki never moves, renames or deletes a file here.
/// Hidden and system files and links are not listed.
/// </summary>
public sealed class DinkTvLibrary
{
    /// <summary>The folder's name at the top of Haki Desktop.</summary>
    public const string FolderName = "Dink TV";

    /// <summary>The host the folder is mapped to, read only.</summary>
    public const string VideoHost = "dinktv.local";

    /// <summary>The most files listed (open item 5).</summary>
    public const int MaxListed = 500;

    private static readonly string[] PlayableEndings = { ".mp4", ".webm" };

    private static readonly EnumerationOptions TopOnly = new()
    {
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System,
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
    };

    private readonly string _exeFolder;

    /// <param name="place">The Haki Desktop found by place (P34); no Haki Desktop means no folder and no videos.</param>
    public DinkTvLibrary(HakiDesktopPlace place)
    {
        _exeFolder = place.ExeFolder;
        Folder = place.Found is null ? null : Path.Combine(place.Found, FolderName);
    }

    /// <summary>Full path of Haki Desktop\Dink TV, or null when Haki does not run from a Haki Desktop found by place.</summary>
    public string? Folder { get; }

    /// <summary>
    /// Makes Haki Desktop\Dink TV when it is missing, once; the folder only, never a file in it. Returns null when the
    /// folder is there and may be read, else why not.
    /// </summary>
    public ToolMessage? EnsureFolder()
    {
        if (Folder is null)
        {
            return new ToolMessage("DINKTv", "no videos", $"Haki runs from {_exeFolder}, not from a Haki Desktop, so it has no Dink TV folder to read.", "Open Haki from its shortcut in Haki Desktop.");
        }

        try
        {
            if (File.Exists(Folder))
            {
                return new ToolMessage("DINKTv", "no videos", $"A file named {FolderName} is in Haki Desktop, where its folder goes.", "Move that file out of Haki Desktop, then open DINKTv again.");
            }

            if (!Directory.Exists(Folder))
            {
                Directory.CreateDirectory(Folder);
                return null;
            }

            return new DirectoryInfo(Folder).Attributes.HasFlag(FileAttributes.ReparsePoint)
                ? new ToolMessage("DINKTv", "no videos", $"{Folder} is a link to another place.", "Make Dink TV a real folder in Haki Desktop.")
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ToolMessage("DINKTv", "no videos", $"{Folder} could not be made or read ({ex.Message}).", "Check Haki Desktop, then open DINKTv again.");
        }
    }

    /// <summary>Lists the folder for the page, with the catalog's cards and art. Makes the folder first when it is missing.</summary>
    public DinkTvState Read(DinkTvCatalog catalog, IReadOnlyList<ToolMessage> catalogProblems)
    {
        var problems = new List<ToolMessage>(catalogProblems);
        var videos = new List<DinkTvVideo>();
        int count = 0;
        ToolMessage? folderProblem = EnsureFolder();
        if (folderProblem is not null)
        {
            problems.Add(folderProblem);
        }
        else
        {
            try
            {
                FileInfo[] files = new DirectoryInfo(Folder!).EnumerateFiles("*", TopOnly)
                    .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                count = files.Length;
                videos.AddRange(files.Take(MaxListed).Select(ToVideo));
                if (count > MaxListed)
                {
                    problems.Add(new ToolMessage("DINKTv", "listed in part", $"{count} files are in {FolderName}; the first {MaxListed} by name are listed.", "Move some files out of Dink TV to see the rest."));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add(new ToolMessage("DINKTv", "no videos", $"{Folder} could not be read ({ex.Message}).", "Check Haki Desktop, then open DINKTv again."));
            }
        }

        return new DinkTvState(Folder, catalog.Cards, videos, count, catalog.HeaderAddress, catalog.AltBackgroundAddress, problems);
    }

    private static DinkTvVideo ToVideo(FileInfo file)
    {
        string ending = file.Extension.ToLowerInvariant();
        bool playable = PlayableEndings.Contains(ending);
        string? reason = playable ? null
            : ending == ".ogv" ? "It is Ogg Theora, which Haki's player cannot be counted on to play. Convert it to MP4 or WebM outside Haki."
            : "Only MP4 and WebM files play here.";
        string? address = playable ? $"https://{VideoHost}/" + Uri.EscapeDataString(file.Name) : null;
        return new DinkTvVideo(file.Name, file.Length, new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero), playable, address, reason);
    }
}
