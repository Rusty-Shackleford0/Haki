using System;
using System.Linq;
using Haki.Contracts;

namespace Haki.Packages;

/// <summary>
/// The strict value patterns of D5-02 DR10 for the checks inside WSL. Owned by the payload catalog (P3), shared with the
/// pre-flight checker (P16) and the WSL probe (P16), which check every value again before it is used. A value that fails
/// never reaches wsl.exe, a fix command or the page. One rule is stricter than DR10: the first character of every name
/// must be a letter or a digit, so no value can be read as an option by dpkg-query, pip or wsl.exe.
/// </summary>
public static class RequirementPattern
{
    /// <summary>The longest value taken, 64 characters.</summary>
    public const int MaxLength = 64;

    /// <summary>True for the six checks that run inside WSL (D5-01 3b.1).</summary>
    public static bool IsInsideWsl(PreflightCheck check)
    {
        return check is PreflightCheck.NamedDistribution
            or PreflightCheck.PythonVersion
            or PreflightCheck.AptPackage
            or PreflightCheck.VenvPresent
            or PreflightCheck.PipPackage
            or PreflightCheck.DongleInWsl;
    }

    /// <summary>Why value does not fit check, in plain words; null when it fits. Only for the checks inside WSL.</summary>
    public static string? Problem(PreflightCheck check, string? value)
    {
        return check switch
        {
            PreflightCheck.DongleInWsl when value is not null => "Its Dongle in WSL check takes no value.",
            PreflightCheck.DongleInWsl => null,
            _ when value is null => "Its " + check + " check needs a value.",
            PreflightCheck.NamedDistribution when !IsName(value) => "Its distribution name must be letters, digits and . _ + - only, starting with a letter or digit.",
            PreflightCheck.AptPackage when !IsName(value) => "Its apt package must be letters, digits and . _ + - only, starting with a letter or digit.",
            PreflightCheck.PythonVersion when !IsPythonVersion(value) => "Its Python version must be numbers with dots, for example 3.12.",
            PreflightCheck.VenvPresent when !IsVenv(value) => "Its venv folder must start ~/ and use letters, digits and . _ + - / only.",
            PreflightCheck.PipPackage when !TryPip(value, out _, out _, out _) => "Its pip requirement must be a package name, then >= or ==, then a version, for example numpy>=1.26.",
            _ => null,
        };
    }

    /// <summary>A distribution name or an apt package name: letters, digits and . _ + -, starting with a letter or digit.</summary>
    public static bool IsName(string? value)
    {
        return value is { Length: > 0 and <= MaxLength }
            && char.IsAsciiLetterOrDigit(value[0])
            && value.All(IsNameChar);
    }

    /// <summary>One to three numbers of one to four digits, joined by dots, for example 3.12.</summary>
    public static bool IsPythonVersion(string? value)
    {
        return IsNumbers(value, 3);
    }

    /// <summary>A folder under the Linux home: ~/ then segments of letters, digits and . _ + -, none of them . or ..</summary>
    public static bool IsVenv(string? value)
    {
        if (value is null || value.Length > MaxLength || !value.StartsWith("~/", StringComparison.Ordinal))
        {
            return false;
        }

        string[] parts = value[2..].Split('/');
        return parts.All(p => p.Length > 0 && p != "." && p != ".." && p.All(IsNameChar));
    }

    /// <summary>A pip requirement: a package name, then >= or ==, then a version of numbers with dots, for example pyrtlsdr==0.3.0.</summary>
    public static bool TryPip(string? value, out string name, out string comparer, out string version)
    {
        name = comparer = version = string.Empty;
        if (value is null || value.Length > MaxLength)
        {
            return false;
        }

        int at = value.IndexOf(">=", StringComparison.Ordinal);
        if (at < 0)
        {
            at = value.IndexOf("==", StringComparison.Ordinal);
        }

        if (at <= 0)
        {
            return false;
        }

        string left = value[..at];
        string right = value[(at + 2)..];
        if (!IsName(left) || !IsNumbers(right, 5))
        {
            return false;
        }

        name = left;
        comparer = value.Substring(at, 2);
        version = right;
        return true;
    }

    private static bool IsNumbers(string? value, int most)
    {
        if (value is null || value.Length > MaxLength)
        {
            return false;
        }

        string[] parts = value.Split('.');
        return parts.Length <= most && parts.All(p => p.Length is > 0 and <= 4 && p.All(char.IsAsciiDigit));
    }

    private static bool IsNameChar(char c)
    {
        return char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '+' or '-';
    }
}
