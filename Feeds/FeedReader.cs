using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Haki.Contracts;

namespace Haki.Feeds;

/// <summary>
/// Reads RSS 2.0, RSS 1.0, Atom and YouTube feeds into feed items. Process P19 (H-02 R19).
/// Text only: titles lose their markup, and nothing from the feed is kept that could run. The XML is read with
/// DTDs ignored and no resolver, so a feed cannot pull in outside files or entities.
/// </summary>
public sealed class FeedReader
{
    public const int MaxItemsPerFeed = 50;
    public const int MaxTitleLength = 200;

    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
    private static readonly XNamespace Media = "http://search.yahoo.com/mrss/";
    private static readonly Regex Tags = new("<[^>]*>", RegexOptions.Compiled);
    private static readonly Regex Space = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex FirstImage = new("<img[^>]+src\\s*=\\s*[\"']([^\"']+)[\"']", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Reads the feed. Throws FormatException or XmlException when it is not a feed Haki can read.</summary>
    public IReadOnlyList<FeedItem> Read(byte[] body, FeedSource source, DateTimeOffset fetchedAt)
    {
        XElement root = Load(body).Root ?? throw new FormatException("The feed is empty.");
        IEnumerable<FeedItem?> items = root.Name.LocalName switch
        {
            "rss" or "RDF" => ReadRss(root, source, fetchedAt),
            "feed" when root.Name.Namespace == Atom => ReadAtom(root, source, fetchedAt),
            _ => throw new FormatException("It is not an RSS or Atom feed."),
        };

        return items
            .OfType<FeedItem>()
            .GroupBy(item => item.Id)
            .Select(group => group.First())
            .Take(MaxItemsPerFeed)
            .ToArray();
    }

    private static XDocument Load(byte[] body)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersFromEntities = 0,
        };
        using var stream = new MemoryStream(body);
        using XmlReader reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader);
    }

    private static IEnumerable<FeedItem?> ReadRss(XElement root, FeedSource source, DateTimeOffset fetchedAt)
    {
        foreach (XElement item in root.Descendants().Where(element => element.Name.LocalName == "item"))
        {
            string? link = Child(item, "link");
            if (string.IsNullOrWhiteSpace(link))
            {
                XElement? guid = item.Elements().FirstOrDefault(element => element.Name.LocalName == "guid");
                bool permaLink = (string?)guid?.Attribute("isPermaLink") != "false";
                link = permaLink ? guid?.Value : null;
            }

            string? image = MediaImage(item)
                ?? item.Elements().Where(element => element.Name.LocalName == "enclosure"
                        && ((string?)element.Attribute("type") ?? string.Empty).StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    .Select(element => (string?)element.Attribute("url"))
                    .FirstOrDefault()
                ?? ImageInHtml(item.Elements().Where(element => element.Name.LocalName is "encoded" or "description").Select(element => element.Value));

            yield return Make(source, fetchedAt, Child(item, "title"), link, Child(item, "pubDate") ?? Child(item, "date"), image);
        }
    }

    private static IEnumerable<FeedItem?> ReadAtom(XElement root, FeedSource source, DateTimeOffset fetchedAt)
    {
        foreach (XElement entry in root.Elements(Atom + "entry"))
        {
            string? link = entry.Elements(Atom + "link")
                .Where(element => (string?)element.Attribute("rel") is null or "alternate")
                .Select(element => (string?)element.Attribute("href"))
                .FirstOrDefault();
            string? image = MediaImage(entry)
                ?? ImageInHtml(new[] { (string?)entry.Element(Atom + "content"), (string?)entry.Element(Atom + "summary") });
            string? date = (string?)entry.Element(Atom + "published") ?? (string?)entry.Element(Atom + "updated");
            yield return Make(source, fetchedAt, (string?)entry.Element(Atom + "title"), link, date, image);
        }
    }

    /// <summary>The first child with this local name in no namespace or the parent's own namespace.</summary>
    private static string? Child(XElement parent, string localName)
    {
        return parent.Elements()
            .FirstOrDefault(element => element.Name.LocalName == localName
                && (element.Name.Namespace == XNamespace.None || element.Name.Namespace == parent.Name.Namespace
                    || localName == "date"))
            ?.Value;
    }

    private static string? MediaImage(XElement element)
    {
        return element.Descendants(Media + "thumbnail").Select(thumb => (string?)thumb.Attribute("url")).FirstOrDefault(url => url is not null)
            ?? element.Descendants(Media + "content")
                .Where(content => (string?)content.Attribute("medium") == "image"
                    || ((string?)content.Attribute("type") ?? string.Empty).StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                .Select(content => (string?)content.Attribute("url"))
                .FirstOrDefault(url => url is not null);
    }

    private static string? ImageInHtml(IEnumerable<string?> html)
    {
        foreach (string? text in html)
        {
            if (text is not null)
            {
                Match match = FirstImage.Match(text);
                if (match.Success)
                {
                    return WebUtility.HtmlDecode(match.Groups[1].Value);
                }
            }
        }

        return null;
    }

    private static FeedItem? Make(FeedSource source, DateTimeOffset fetchedAt, string? title, string? link, string? date, string? image)
    {
        string cleanTitle = PlainText(title);
        if (cleanTitle.Length == 0
            || !Uri.TryCreate(link?.Trim(), UriKind.Absolute, out Uri? address)
            || (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        DateTimeOffset published = DateTimeOffset.TryParse(date?.Trim(), CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed)
            ? parsed
            : fetchedAt;
        if (published > fetchedAt)
        {
            published = fetchedAt;
        }

        string? thumbnail = Uri.TryCreate(image?.Trim(), UriKind.Absolute, out Uri? imageAddress) && imageAddress.Scheme == Uri.UriSchemeHttps
            ? imageAddress.AbsoluteUri
            : null;
        string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address.AbsoluteUri))).ToLowerInvariant();
        return new FeedItem(id, source.Name, source.Category, cleanTitle, address.AbsoluteUri, published, thumbnail);
    }

    private static string PlainText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string plain = Space.Replace(WebUtility.HtmlDecode(Tags.Replace(text, " ")), " ").Trim();
        return plain.Length > MaxTitleLength ? plain[..MaxTitleLength].TrimEnd() : plain;
    }
}
