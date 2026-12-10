using System;
using System.Net;
using System.Net.Sockets;

namespace Haki.Browse;

/// <summary>
/// Decides which addresses the browse view may open or load. Process P9 (H-02 R5).
/// Refused: every haki.local host, localhost, file: and any scheme but http and https, and loopback and
/// private addresses. A site whose name only resolves to a private address is not caught here; Haki does
/// not look names up.
/// </summary>
public sealed class BrowseGuard
{
    /// <summary>True when the address may load; otherwise false with the reason in plain words.</summary>
    public bool IsAllowed(Uri address, out string reason)
    {
        if (address.Scheme == "about" && address.AbsoluteUri == "about:blank")
        {
            reason = string.Empty;
            return true;
        }

        if (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp)
        {
            reason = $"Only web addresses open in Haki, and this one starts with {address.Scheme}:.";
            return false;
        }

        string host = address.DnsSafeHost.TrimEnd('.').ToLowerInvariant();
        if (host == "haki.local" || host.EndsWith(".haki.local", StringComparison.Ordinal))
        {
            reason = "Haki's own pages never open in the browse view.";
            return false;
        }

        if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal))
        {
            reason = "Addresses on this machine never open in the browse view.";
            return false;
        }

        if (IPAddress.TryParse(host, out IPAddress? ip) && IsLocalOrPrivate(ip))
        {
            reason = "Addresses on this machine or the home network never open in the browse view.";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>Loopback, unspecified, private, link local, shared (100.64.0.0/10) and unique local addresses.</summary>
    private static bool IsLocalOrPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] b = ip.GetAddressBytes();
            return b[0] == 0
                || b[0] == 10
                || b[0] == 127
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 100 && (b[1] & 0xC0) == 64);
        }

        return ip.Equals(IPAddress.IPv6Any)
            || ip.IsIPv6LinkLocal
            || ip.IsIPv6SiteLocal
            || ip.IsIPv6UniqueLocal;
    }
}
