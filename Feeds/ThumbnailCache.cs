using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Haki.Contracts;

namespace Haki.Feeds;

/// <summary>
/// Thumbnails fetched by Haki and kept in %LOCALAPPDATA%\Haki\Thumbs (H-02 R18). Process P24. Each is fetched
/// through the feed fetcher from a listed image host only, kept only if it is a JPEG, PNG, GIF or WebP image,
/// named by the SHA-256 of its address, and deleted 25 days after it was fetched. The landing page sees only
/// https://thumbs.haki.local, mapped to this folder.
/// </summary>
public sealed class ThumbnailCache
{
    public const string Host = "thumbs.haki.local";
    public const long MaxBytes = 1_048_576;
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(25);

    private readonly string _folder;
    private readonly FeedFetcher _fetcher;

    public ThumbnailCache(string folder, FeedFetcher fetcher)
    {
        _folder = folder;
        _fetcher = fetcher;
    }

    /// <summary>The cache folder, for the thumbs.haki.local mapping.</summary>
    public string Folder => _folder;

    /// <summary>The cached copy's address on thumbs.haki.local, or null when it is not cached.</summary>
    public string? AddressFor(string? imageAddress)
    {
        string? file = CachedFile(imageAddress);
        return file is null ? null : $"https://{Host}/{Path.GetFileName(file)}";
    }

    /// <summary>
    /// Fetches the item's thumbnail if it is not cached yet. Returns the image host when it was skipped because the
    /// host is not listed for the source, so the Feeds tab can name it; otherwise null.
    /// </summary>
    public async Task<string?> EnsureAsync(FeedItem item, FeedSource source, CancellationToken token)
    {
        if (item.ThumbnailAddress is null || CachedFile(item.ThumbnailAddress) is not null
            || !Uri.TryCreate(item.ThumbnailAddress, UriKind.Absolute, out Uri? address))
        {
            return null;
        }

        if (!FeedCatalog.HostAllowed(address.Host, source.ImageHosts))
        {
            return address.Host;
        }

        var (body, _) = await _fetcher.GetAsync(address, source.ImageHosts, MaxBytes, token);
        string? extension = body is null ? null : ImageExtension(body);
        if (body is null || extension is null)
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(_folder);
            await File.WriteAllBytesAsync(Path.Combine(_folder, Stem(item.ThumbnailAddress) + extension), body, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A thumbnail that cannot be written is left out; its tile shows its category color instead.
        }

        return null;
    }

    /// <summary>Deletes thumbnails fetched more than 25 days ago. Run at start and once a day.</summary>
    public void Prune(DateTimeOffset now)
    {
        foreach (FileInfo file in Files())
        {
            if (file.LastWriteTimeUtc < (now - KeepFor).UtcDateTime)
            {
                TryDelete(file);
            }
        }
    }

    /// <summary>The cache's size, and when its oldest thumbnail was fetched (null when empty).</summary>
    public (long Bytes, DateTimeOffset? Oldest) Stats()
    {
        FileInfo[] files = Files();
        return files.Length == 0
            ? (0, null)
            : (files.Sum(file => file.Length), new DateTimeOffset(files.Min(file => file.LastWriteTimeUtc), TimeSpan.Zero));
    }

    /// <summary>Deletes every cached thumbnail.</summary>
    public ToolMessage? Clear()
    {
        int left = 0;
        foreach (FileInfo file in Files())
        {
            if (!TryDelete(file))
            {
                left++;
            }
        }

        return left == 0
            ? null
            : new ToolMessage("Thumbnail cache", "partly cleared", $"{left} files could not be deleted.", "Close Haki and clear again at the next start.");
    }

    private string? CachedFile(string? imageAddress)
    {
        if (string.IsNullOrEmpty(imageAddress) || !Directory.Exists(_folder))
        {
            return null;
        }

        return Directory.EnumerateFiles(_folder, Stem(imageAddress) + ".*").FirstOrDefault();
    }

    private FileInfo[] Files()
    {
        return Directory.Exists(_folder) ? new DirectoryInfo(_folder).GetFiles() : Array.Empty<FileInfo>();
    }

    private static bool TryDelete(FileInfo file)
    {
        try
        {
            file.Delete();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string Stem(string address)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address))).ToLowerInvariant();
    }

    /// <summary>The file extension for a JPEG, PNG, GIF or WebP image, or null for anything else.</summary>
    private static string? ImageExtension(byte[] body)
    {
        if (body.Length >= 3 && body[0] == 0xFF && body[1] == 0xD8 && body[2] == 0xFF)
        {
            return ".jpg";
        }

        if (body.Length >= 8 && body[0] == 0x89 && body[1] == 0x50 && body[2] == 0x4E && body[3] == 0x47)
        {
            return ".png";
        }

        if (body.Length >= 4 && body[0] == (byte)'G' && body[1] == (byte)'I' && body[2] == (byte)'F' && body[3] == (byte)'8')
        {
            return ".gif";
        }

        if (body.Length >= 12 && Encoding.ASCII.GetString(body, 0, 4) == "RIFF" && Encoding.ASCII.GetString(body, 8, 4) == "WEBP")
        {
            return ".webp";
        }

        return null;
    }
}
