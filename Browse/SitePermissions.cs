using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Haki.Contracts;
using Haki.Settings;
using Microsoft.Web.WebView2.Core;

namespace Haki.Browse;

/// <summary>
/// Answers site permission requests on the browse view. Process P12 (H-02 R10).
/// Asks with three choices: allow for this session (memory only), allow for 25 days (kept in settings,
/// removed 25 days after it was granted), or deny for this session. No answer counts as deny.
/// The prompt itself is the PermissionPrompt view; it reaches this class through the ask function.
/// </summary>
public sealed class SitePermissions
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(25);

    private readonly SettingsStore _store;
    private readonly Func<string, CoreWebView2PermissionKind, Task<PermissionChoice>> _ask;
    private readonly List<PermissionGrant> _session = new();
    private readonly HashSet<(string Site, CoreWebView2PermissionKind Kind)> _deniedThisSession = new();

    /// <param name="store">Where 25 day grants are kept.</param>
    /// <param name="ask">Shows the prompt for a site and permission and returns the operator's choice.</param>
    public SitePermissions(SettingsStore store, Func<string, CoreWebView2PermissionKind, Task<PermissionChoice>> ask)
    {
        _store = store;
        _ask = ask;
    }

    /// <summary>Raised with a tool message when something goes wrong.</summary>
    public event Action<ToolMessage>? Reported;

    /// <summary>Handler for the browse view's PermissionRequested event.</summary>
    public async void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs args)
    {
        args.SavesInProfile = false;
        string site = SiteOf(args.Uri);
        CoreWebView2PermissionKind kind = args.PermissionKind;
        if (site.Length == 0 || _deniedThisSession.Contains((site, kind)))
        {
            args.State = CoreWebView2PermissionState.Deny;
            return;
        }

        if (IsAllowed(site, kind, DateTimeOffset.Now))
        {
            args.State = CoreWebView2PermissionState.Allow;
            return;
        }

        CoreWebView2Deferral deferral = args.GetDeferral();
        try
        {
            PermissionChoice choice;
            try
            {
                choice = await _ask(site, kind);
            }
            catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException)
            {
                choice = PermissionChoice.Deny;
            }

            args.State = Apply(site, kind, choice);
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>Removes 25 day grants that are past their time. Run at start and once a day.</summary>
    public void Prune(DateTimeOffset now)
    {
        IReadOnlyList<PermissionGrant> kept = _store.Current.KeptPermissions;
        PermissionGrant[] live = kept.Where(grant => grant.GrantedAt + KeepFor > now).ToArray();
        if (live.Length != kept.Count)
        {
            Save(live);
        }
    }

    /// <summary>Removes one kept grant, named as the Settings page names it.</summary>
    public void Remove(string site, string permission)
    {
        if (!Enum.TryParse(permission, true, out CoreWebView2PermissionKind kind))
        {
            return;
        }

        _session.RemoveAll(grant => grant.Site == site && grant.Kind == kind);
        PermissionGrant[] live = _store.Current.KeptPermissions
            .Where(grant => !(grant.Site == site && grant.Kind == kind))
            .ToArray();
        Save(live);
    }

    /// <summary>Forgets every grant and every deny, kept and session.</summary>
    public void ClearAll()
    {
        _session.Clear();
        _deniedThisSession.Clear();
        Save(Array.Empty<PermissionGrant>());
    }

    private bool IsAllowed(string site, CoreWebView2PermissionKind kind, DateTimeOffset now)
    {
        return _session.Any(grant => grant.Site == site && grant.Kind == kind)
            || _store.Current.KeptPermissions.Any(grant =>
                grant.Site == site && grant.Kind == kind && grant.GrantedAt + KeepFor > now);
    }

    private CoreWebView2PermissionState Apply(string site, CoreWebView2PermissionKind kind, PermissionChoice choice)
    {
        switch (choice)
        {
            case PermissionChoice.AllowSession:
                _session.Add(new PermissionGrant(site, kind, DateTimeOffset.Now, PermissionGrant.Span.Session));
                return CoreWebView2PermissionState.Allow;

            case PermissionChoice.AllowDays25:
                var grant = new PermissionGrant(site, kind, DateTimeOffset.Now, PermissionGrant.Span.Days25);
                PermissionGrant[] kept = _store.Current.KeptPermissions
                    .Where(old => !(old.Site == site && old.Kind == kind))
                    .Append(grant)
                    .ToArray();
                if (!Save(kept))
                {
                    _session.Add(grant with { Lasts = PermissionGrant.Span.Session });
                }

                return CoreWebView2PermissionState.Allow;

            default:
                _deniedThisSession.Add((site, kind));
                return CoreWebView2PermissionState.Deny;
        }
    }

    private bool Save(IReadOnlyList<PermissionGrant> kept)
    {
        ToolMessage? problem = _store.Save(_store.Current with { KeptPermissions = kept });
        if (problem is not null)
        {
            Reported?.Invoke(problem);
            return false;
        }

        return true;
    }

    /// <summary>The site's origin, for example "https://example.org"; empty for anything but http and https.</summary>
    private static string SiteOf(string address)
    {
        return Uri.TryCreate(address, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri.GetLeftPart(UriPartial.Authority)
            : string.Empty;
    }
}
