using System;
using System.Collections.Generic;
using System.Linq;
using Haki.Contracts;

namespace Haki.Settings;

/// <summary>
/// Builds search addresses and keeps the engine settings valid. Process P4.
/// Haki sends the query only: no ID, no cookie of its own, nothing else (H-02 R12).
/// </summary>
public static class SearchRouter
{
    private static readonly IReadOnlyDictionary<SearchEngine, string> SearchAddress = new Dictionary<SearchEngine, string>
    {
        [SearchEngine.Brave] = "https://search.brave.com/search?q=",
        [SearchEngine.DuckDuckGo] = "https://duckduckgo.com/?q=",
        [SearchEngine.Mojeek] = "https://www.mojeek.com/search?q=",
    };

    /// <summary>The address that searches the given engine for the query.</summary>
    public static Uri Address(SearchEngine engine, string query)
    {
        return new Uri(SearchAddress[engine] + Uri.EscapeDataString(query.Trim()));
    }

    /// <summary>The engine to use: the one asked for when it is switched on, otherwise the default.</summary>
    public static SearchEngine Choose(HakiSettings settings, SearchEngine? asked)
    {
        return asked is SearchEngine engine && settings.EnginesOn.Contains(engine) ? engine : settings.DefaultEngine;
    }

    /// <summary>False when the engine is the last one on (H-01 section 5: the last engine cannot be switched off).</summary>
    public static bool CanTurnOff(HakiSettings settings, SearchEngine engine)
    {
        return !(settings.EnginesOn.Count == 1 && settings.EnginesOn[0] == engine);
    }

    /// <summary>
    /// Keeps at least one engine on, with no repeats and only known engines, and makes the default one of
    /// the engines that are on. With none on, all three come back on with Brave as the default.
    /// </summary>
    public static HakiSettings Normalize(HakiSettings settings)
    {
        SearchEngine[] on = settings.EnginesOn
            .Where(engine => SearchAddress.ContainsKey(engine))
            .Distinct()
            .ToArray();
        if (on.Length == 0)
        {
            on = new[] { SearchEngine.Brave, SearchEngine.DuckDuckGo, SearchEngine.Mojeek };
        }

        SearchEngine fallback = on.Contains(SearchEngine.Brave) ? SearchEngine.Brave : on[0];
        SearchEngine chosen = on.Contains(settings.DefaultEngine) ? settings.DefaultEngine : fallback;
        return settings with { EnginesOn = on, DefaultEngine = chosen };
    }

    /// <summary>
    /// Reads the address bar. Text with a scheme ("https://", "file:", "about:") is taken as an address and
    /// left to the browse guard to allow or refuse. A single word with a dot, or "localhost", is taken as a
    /// site and opened over https. Anything else is searched with the default engine. Empty text gives null.
    /// </summary>
    public static Uri? FromAddressBar(string text, HakiSettings settings)
    {
        string typed = text.Trim();
        if (typed.Length == 0)
        {
            return null;
        }

        bool hasScheme = typed.Contains("://", StringComparison.Ordinal)
            || typed.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || typed.StartsWith("about:", StringComparison.OrdinalIgnoreCase);
        if (hasScheme && Uri.TryCreate(typed, UriKind.Absolute, out Uri? address))
        {
            return address;
        }

        bool oneWord = !typed.Any(char.IsWhiteSpace);
        bool looksLikeSite = typed.Contains('.', StringComparison.Ordinal)
            || typed.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || typed.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase);
        if (oneWord && looksLikeSite && !typed.StartsWith('.')
            && Uri.TryCreate("https://" + typed, UriKind.Absolute, out Uri? site))
        {
            return site;
        }

        return Address(settings.DefaultEngine, typed);
    }
}
