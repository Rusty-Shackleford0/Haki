using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Haki.Contracts;

namespace Haki.Packages;

/// <summary>
/// The name, path and needs rules a tool package is checked by, and the JSON rules it is read with. Owned by the package
/// reader (P32), shared with the pre-flight checker (P35) and the registration writer (P34). Every member is copied byte
/// for byte from Installer 1.4's PayloadCatalog (P3); its payload.json loading is left out, because Haki has no payload.
/// </summary>
public static class PackageRules
{
    /// <summary>The same JSON rules Haki uses: camelCase names, enums as text, indented when written.</summary>
    public static readonly JsonSerializerOptions Json = CreateJson();

    /// <summary>What every item needs, whatever its requires list says (D5-01 3a.1).</summary>
    public static readonly IReadOnlyList<Requirement> EveryItemNeeds = new[]
    {
        new Requirement(PreflightCheck.DotNetDesktopRuntime, "9", RequirementLevel.Warn),
        new Requirement(PreflightCheck.WebView2Runtime, null, RequirementLevel.Warn),
    };

    private static readonly char[] NameBad = { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };

    /// <summary>
    /// True for a path relative to a folder that stays inside it: not rooted, no drive or colon,
    /// no empty, "." or ".." segment.
    /// </summary>
    public static bool IsSafeRelative(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains(':'))
        {
            return false;
        }

        string[] parts = path.Replace('\\', '/').Split('/');
        return parts.All(part => part.Length > 0 && part != "." && part != "..");
    }

    /// <summary>True for a plain name with no path characters, 1 to 40 characters.</summary>
    public static bool IsPlainName(string? name)
    {
        return !string.IsNullOrWhiteSpace(name)
            && name.Length <= 40
            && name.IndexOfAny(NameBad) < 0
            && name.Trim() == name
            && name != "."
            && name != ".."
            && !name.EndsWith('.');
    }

    /// <summary>
    /// A tool package's needs, checked by the payload rules with Block allowed (D7-01 3.1 check 6). Any entry that fails
    /// fails the package: nothing is left out. Returns the item with .NET 9 and WebView2 added, or why it fails.
    /// </summary>
    public static (PayloadItem? Item, string? Problem) CheckPackageNeeds(PayloadItem item)
    {
        string? problem = RequiresProblem(item.Requires, allowBlock: true);
        if (problem is not null)
        {
            return (null, problem);
        }

        var (kept, dropped) = WithCheckedWslValues(item);
        return dropped.Count > 0 ? (null, dropped[0]) : (WithEveryItemNeeds(kept), null);
    }

    private static string? RequiresProblem(IReadOnlyList<Requirement>? requires, bool allowBlock)
    {
        if (requires is null)
        {
            return null;
        }

        var seen = new HashSet<PreflightCheck>();
        foreach (Requirement? need in requires)
        {
            if (need is null)
            {
                return "Its requires list has an empty entry.";
            }

            if (!Enum.IsDefined(need.Check) || !Enum.IsDefined(need.Level))
            {
                return "Its requires list names a check or level this installer does not know.";
            }

            if (need.Level == RequirementLevel.Block && !allowBlock)
            {
                return "Its requires list uses the level Block, which is for tool packages only.";
            }

            // The checks inside WSL are checked entry by entry in WithCheckedWslValues, so one bad value leaves out only its entry.
            if (RequirementPattern.IsInsideWsl(need.Check))
            {
                continue;
            }

            if (!seen.Add(need.Check))
            {
                return "Its requires list names " + need.Check + " twice.";
            }

            string? problem = need.Check switch
            {
                PreflightCheck.PortFree when !IsPort(need.Value) => "Its port must be a number from 1024 to 65535.",
                PreflightCheck.DotNetDesktopRuntime when need.Value is not null && (need.Value.Length is 0 or > 3 || !need.Value.All(char.IsAsciiDigit)) => "Its .NET version must be a major version number, for example 9.",
                PreflightCheck.PortFree or PreflightCheck.DotNetDesktopRuntime => null,
                _ when need.Value is not null => "Its " + need.Check + " check takes no value.",
                _ => null,
            };
            if (problem is not null)
            {
                return problem;
            }
        }

        return null;
    }

    /// <summary>
    /// The item with every requires entry of a check inside WSL that fails DR10, repeats where it may not, or has no
    /// venv to belong to left out, and the reason for each one left out. Entries of the other checks pass through.
    /// </summary>
    private static (PayloadItem Item, IReadOnlyList<string> Dropped) WithCheckedWslValues(PayloadItem item)
    {
        if (item.Requires is null)
        {
            return (item, Array.Empty<string>());
        }

        var kept = new List<Requirement>();
        var dropped = new List<string>();
        var once = new HashSet<PreflightCheck>();
        var aptSeen = new HashSet<string>(StringComparer.Ordinal);
        var pipSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Requirement need in item.Requires)
        {
            if (!RequirementPattern.IsInsideWsl(need.Check))
            {
                kept.Add(need);
                continue;
            }

            string? problem = RequirementPattern.Problem(need.Check, need.Value);
            if (problem is null && need.Check == PreflightCheck.AptPackage && !aptSeen.Add(need.Value!))
            {
                problem = "Its requires list names the apt package " + need.Value + " twice.";
            }

            if (problem is null && need.Check == PreflightCheck.PipPackage
                && RequirementPattern.TryPip(need.Value, out string name, out _, out _) && !pipSeen.Add(name))
            {
                problem = "Its requires list names the pip package " + name + " twice.";
            }

            if (problem is null && need.Check is not (PreflightCheck.AptPackage or PreflightCheck.PipPackage) && !once.Add(need.Check))
            {
                problem = "Its requires list names " + need.Check + " twice.";
            }

            if (problem is null)
            {
                kept.Add(need);
            }
            else
            {
                dropped.Add(problem);
            }
        }

        // A pip package is read through the item's own venv, so it needs a VenvPresent entry that passed.
        if (!kept.Any(r => r.Check == PreflightCheck.VenvPresent))
        {
            int pips = kept.RemoveAll(r => r.Check == PreflightCheck.PipPackage);
            if (pips > 0)
            {
                dropped.Add("Its pip packages need a VenvPresent entry to be read through, and it has none that passed.");
            }
        }

        return (item with { Requires = kept }, dropped);
    }

    private static bool IsPort(string? value)
    {
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is >= 1024 and <= 65535;
    }

    private static PayloadItem WithEveryItemNeeds(PayloadItem item)
    {
        var needs = EveryItemNeeds.Where(n => item.Requires is null || item.Requires.All(r => r.Check != n.Check)).ToList();
        if (item.Requires is not null)
        {
            needs.AddRange(item.Requires);
        }

        return item with { Requires = needs };
    }

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
