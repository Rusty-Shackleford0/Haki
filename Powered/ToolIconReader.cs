using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using Haki.Contracts;

namespace Haki.Powered;

/// <summary>
/// Reads a tool's own .ico for the Haki Powered drop down and the tool page. Process P28.
/// Read only: the icon is opened for reading, never written, and nothing in it runs (H-02 R23).
/// The drop down gets the 16 px frame; the card gets the 64 px frame, or the largest under it, as PNG.
/// A tool with no usable icon gets nulls, and the pages show Haki.ico dimmed.
/// </summary>
public sealed class ToolIconReader
{
    /// <summary>The frame size the drop down shows.</summary>
    public const int MenuSize = 16;

    /// <summary>The frame size a card shows.</summary>
    public const int CardSize = 64;

    private readonly Dictionary<string, (DateTime Written, long Length, Icon Read)> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The tool's icon frames, or nulls when the tool names no icon. A named icon that cannot be read gives
    /// nulls and a tool message. Results are kept until the icon file's time or size changes.
    /// </summary>
    public (Icon Frames, ToolMessage? Problem) Read(ToolEntry tool, string root)
    {
        if (string.IsNullOrWhiteSpace(tool.IconPath))
        {
            return (Icon.None, null);
        }

        string rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(Path.Combine(rootFull, tool.IconPath));
        if (!path.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || !path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
        {
            return (Icon.None, Problem(tool, "Its icon path leads outside its root or is not an .ico file."));
        }

        var info = new FileInfo(path);
        if (!info.Exists)
        {
            return (Icon.None, Problem(tool, $"The icon {tool.IconPath} is not in its root."));
        }

        if (info.Length > ToolImporter.MaxIconBytes)
        {
            return (Icon.None, Problem(tool, "The icon is larger than 1 MB."));
        }

        if (_cache.TryGetValue(path, out var kept) && kept.Written == info.LastWriteTimeUtc && kept.Length == info.Length)
        {
            return (kept.Read, null);
        }

        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapFrame[] frames = decoder.Frames.ToArray();
            if (frames.Length == 0)
            {
                return (Icon.None, Problem(tool, "The icon holds no images."));
            }

            BitmapSource menu = Frozen(Pick(frames, MenuSize));
            var read = new Icon(CardPng(Pick(frames, CardSize)), menu);
            _cache[path] = (info.LastWriteTimeUtc, info.Length, read);
            return (read, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            return (Icon.None, Problem(tool, $"The icon could not be read ({ex.Message})."));
        }
    }

    /// <summary>The frame of the wanted size; else the largest smaller one; else the smallest larger one.</summary>
    private static BitmapFrame Pick(IReadOnlyList<BitmapFrame> frames, int size)
    {
        BitmapFrame? exact = frames.Where(frame => frame.PixelWidth == size).OrderByDescending(frame => frame.Format.BitsPerPixel).FirstOrDefault();
        if (exact is not null)
        {
            return exact;
        }

        BitmapFrame? under = frames.Where(frame => frame.PixelWidth < size).OrderByDescending(frame => frame.PixelWidth).FirstOrDefault();
        return under ?? frames.OrderBy(frame => frame.PixelWidth).First();
    }

    private static BitmapSource Frozen(BitmapSource frame)
    {
        if (frame.CanFreeze && !frame.IsFrozen)
        {
            frame.Freeze();
        }

        return frame;
    }

    private static string CardPng(BitmapSource frame)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(frame));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return "data:image/png;base64," + Convert.ToBase64String(buffer.ToArray());
    }

    private static ToolMessage Problem(ToolEntry tool, string reason)
    {
        return new ToolMessage(tool.Name, "no icon", reason, "Check iconPath with haki-fingerprint.ps1 -Register and import again; Haki.ico is shown meanwhile.");
    }

    /// <summary>A tool's icon as Haki shows it. Nested because only this reader makes it.</summary>
    /// <param name="CardPng">The card frame as a "data:image/png;base64," address, or null.</param>
    /// <param name="Menu">The drop down frame, frozen so any thread may read it, or null.</param>
    public sealed record Icon(string? CardPng, BitmapSource? Menu)
    {
        /// <summary>No icon: the pages show Haki.ico dimmed.</summary>
        public static readonly Icon None = new(null, null);
    }
}
