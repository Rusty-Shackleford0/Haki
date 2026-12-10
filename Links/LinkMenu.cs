using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Haki.Contracts;
using Haki.Settings;

namespace Haki.Links;

/// <summary>
/// Reads haki-links.json for the Memes drop down (H-02 R21). Process P25. Haki only reads the file; the operator
/// edits it, and a new link shows after a restart with no rebuild. Haki fetches nothing from these sites itself.
/// </summary>
public sealed class LinkMenu
{
    /// <summary>The links that passed every check, in file order.</summary>
    public IReadOnlyList<LinkEntry> Links { get; private set; } = Array.Empty<LinkEntry>();

    public IReadOnlyList<ToolMessage> Load(string path)
    {
        var problems = new List<ToolMessage>();
        if (!File.Exists(path))
        {
            Links = Array.Empty<LinkEntry>();
            problems.Add(new ToolMessage("Memes", "no links", $"{Path.GetFileName(path)} is not beside Haki.", "Put haki-links.json in the Haki folder and start Haki again."));
            return problems;
        }

        LinksFile? file;
        try
        {
            file = JsonSerializer.Deserialize<LinksFile>(File.ReadAllText(path), SettingsStore.Json);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Links = Array.Empty<LinkEntry>();
            problems.Add(new ToolMessage("Memes", "no links", $"The link list could not be read ({ex.Message}).", "Fix haki-links.json and start Haki again."));
            return problems;
        }

        var kept = new List<LinkEntry>();
        foreach (LinkEntry? link in file?.Links ?? Array.Empty<LinkEntry?>())
        {
            bool ok = link is not null
                && !string.IsNullOrWhiteSpace(link.Label)
                && Uri.TryCreate(link.Address, UriKind.Absolute, out Uri? address)
                && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp);
            if (ok && link is not null)
            {
                kept.Add(link);
            }
            else
            {
                problems.Add(new ToolMessage(link?.Label is { Length: > 0 } label ? label : "A Memes link", "left out",
                    "It needs a label and a full web address.", "Fix the entry in haki-links.json and start Haki again."));
            }
        }

        Links = kept;
        return problems;
    }

    /// <summary>The link with this label, or null.</summary>
    public LinkEntry? Find(string label)
    {
        return Links.FirstOrDefault(link => link.Label.Equals(label, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The file's outer shape: { "links": [ entries ] }. Nested because only the link menu reads it.</summary>
    private sealed record LinksFile(IReadOnlyList<LinkEntry?>? Links);
}
