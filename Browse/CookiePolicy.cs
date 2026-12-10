using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Haki.Contracts;
using Microsoft.Web.WebView2.Core;

namespace Haki.Browse;

/// <summary>
/// Cookies on the browse view, as H-02 R7 (1.1) sets them: tracking prevention at Strict, which blocks
/// tracker cookies and storage, and every cookie and all site data wiped at start, at close, and on request.
/// WebView2 has no supported switch that blocks every third party cookie, so none is used. Process P10.
/// </summary>
public sealed class CookiePolicy
{
    /// <summary>Sets tracking prevention to Strict on the browse profile.</summary>
    public void Apply(CoreWebView2Profile profile)
    {
        profile.PreferredTrackingPreventionLevel = CoreWebView2TrackingPreventionLevel.Strict;
    }

    /// <summary>Clears cookies and all site data from the browse profile. Returns a tool message if it fails.</summary>
    public async Task<ToolMessage?> ClearAsync(CoreWebView2Profile profile)
    {
        try
        {
            await profile.ClearBrowsingDataAsync();
            return null;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return new ToolMessage(
                "Browse data",
                "not cleared",
                $"WebView2 could not clear it ({ex.Message}).",
                "Close Haki; it clears again at the next start.");
        }
    }
}
