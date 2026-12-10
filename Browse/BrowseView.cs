using System;
using System.Net;
using System.Threading.Tasks;
using Haki.Contracts;
using Haki.Settings;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Haki.Browse;

/// <summary>
/// The browse view: its own WebView2 environment and profile, kept apart from Haki's pages (H-02 R4).
/// Opens addresses through the guard and the blocklists, and hands permissions and downloads to their
/// processes. No host mappings, no host objects, no bridge (H-02 R5): a page that posts a message is
/// logged and ignored. Process P8.
/// </summary>
public sealed class BrowseView
{
    private readonly BrowseGuard _guard;
    private readonly BlocklistFilter _blocklist;
    private readonly CookiePolicy _cookies;
    private readonly SitePermissions _permissions;
    private readonly BrowseDownloads _downloads;
    private readonly SettingsStore _store;

    private CoreWebView2Environment? _environment;
    private CoreWebView2? _core;
    private WebView2? _view;
    private bool _showingHakiMessage;

    public BrowseView(
        BrowseGuard guard,
        BlocklistFilter blocklist,
        CookiePolicy cookies,
        SitePermissions permissions,
        BrowseDownloads downloads,
        SettingsStore store)
    {
        _guard = guard;
        _blocklist = blocklist;
        _cookies = cookies;
        _permissions = permissions;
        _downloads = downloads;
        _store = store;
    }

    /// <summary>Raised with a tool message for the Activity log.</summary>
    public event Action<ToolMessage>? Reported;

    /// <summary>Raised with the address now showing, for the address bar.</summary>
    public event Action<string>? AddressChanged;

    /// <summary>Raised when the blocklists refuse a request.</summary>
    public event Action? BlockedCountChanged;

    /// <summary>
    /// Creates the browse environment in its own data folder, sets tracking prevention to Strict,
    /// wipes cookies and site data left from the last run, then attaches every guard.
    /// </summary>
    public async Task InitializeAsync(WebView2 view, string dataFolder)
    {
        var options = new CoreWebView2EnvironmentOptions { EnableTrackingPrevention = true };
        _environment = await CoreWebView2Environment.CreateAsync(null, dataFolder, options);
        await view.EnsureCoreWebView2Async(_environment);
        CoreWebView2 core = view.CoreWebView2;
        _core = core;
        _view = view;

        _cookies.Apply(core.Profile);
        Report(await _cookies.ClearAsync(core.Profile));

        CoreWebView2Settings settings = core.Settings;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = true;
        settings.AreDevToolsEnabled = _store.Current.DevToolsOn;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;

        core.NavigationStarting += OnNavigationStarting;
        core.FrameNavigationStarting += OnFrameNavigationStarting;
        core.NewWindowRequested += OnNewWindowRequested;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnWebResourceRequested;
        core.WebMessageReceived += OnWebMessageReceived;
        core.PermissionRequested += _permissions.OnPermissionRequested;
        core.DownloadStarting += _downloads.OnDownloadStarting;
        core.SourceChanged += (_, _) => AddressChanged?.Invoke(core.Source);

        _store.Changed += OnSettingsChanged;
    }

    /// <summary>Opens an address, unless the guard or a content list refuses it.</summary>
    public void Navigate(Uri address)
    {
        if (_core is null)
        {
            return;
        }

        if (!_guard.IsAllowed(address, out string reason))
        {
            ShowHakiMessage(new ToolMessage(address.Host.Length > 0 ? address.Host : address.Scheme, "refused", reason, "Nothing to do."));
            return;
        }

        _core.Navigate(address.AbsoluteUri);
    }

    public void GoBack()
    {
        if (_core is { CanGoBack: true })
        {
            _core.GoBack();
        }
    }

    public void GoForward()
    {
        if (_core is { CanGoForward: true })
        {
            _core.GoForward();
        }
    }

    public void Reload()
    {
        _core?.Reload();
    }

    /// <summary>Clears cookies and site data now. Used by Clear cookies and site data, and at close.</summary>
    public Task<ToolMessage?> ClearDataAsync()
    {
        return _core is null ? Task.FromResult<ToolMessage?>(null) : _cookies.ClearAsync(_core.Profile);
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        // The one load after ShowHakiMessage is Haki's own message page; let it through whatever address
        // WebView2 gives it, so a refusal can never refuse its own message page in a loop.
        if (_showingHakiMessage)
        {
            _showingHakiMessage = false;
            return;
        }

        ToolMessage? refusal = Refusal(args.Uri);
        if (refusal is not null)
        {
            args.Cancel = true;
            ShowHakiMessage(refusal);
        }
    }

    private void OnFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (Refusal(args.Uri) is not null)
        {
            args.Cancel = true;
        }
    }

    /// <summary>Popups and new windows open in this same view, through the same checks.</summary>
    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        args.Handled = true;
        if (Uri.TryCreate(args.Uri, UriKind.Absolute, out Uri? address))
        {
            Navigate(address);
        }
    }

    /// <summary>
    /// Every request a page makes (scripts, images, fetch calls) passes the guard, so a web page cannot reach
    /// this machine or the home network, then the blocklists. Page loads are checked in NavigationStarting.
    /// </summary>
    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (args.ResourceContext == CoreWebView2WebResourceContext.Document
            || !Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out Uri? address)
            || (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp))
        {
            return;
        }

        if (!_guard.IsAllowed(address, out string reason))
        {
            args.Response = Refused();
            Report(new ToolMessage(address.Host, "request refused", reason, "Nothing to do."));
            return;
        }

        if (_blocklist.Match(address) is not null)
        {
            args.Response = Refused();
            _blocklist.Count();
            BlockedCountChanged?.Invoke();
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        Report(new ToolMessage(
            "Browse page message",
            "dropped",
            $"A page at {args.Source} tried to talk to Haki; the browse view has no bridge.",
            "Nothing to do."));
    }

    private void OnSettingsChanged(HakiSettings settings)
    {
        if (_core is not null)
        {
            _core.Settings.AreDevToolsEnabled = settings.DevToolsOn;
        }
    }

    /// <summary>Why a page load is refused, or null when it may load.</summary>
    private ToolMessage? Refusal(string text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? address))
        {
            return new ToolMessage("That address", "refused", "It is not a web address Haki can read.", "Check the address.");
        }

        if (!_guard.IsAllowed(address, out string reason))
        {
            return new ToolMessage(address.Host.Length > 0 ? address.Host : address.Scheme, "refused", reason, "Nothing to do.");
        }

        if (_blocklist.Match(address) is BlockCategory category)
        {
            _blocklist.Count();
            BlockedCountChanged?.Invoke();
            return new ToolMessage(
                address.Host,
                "blocked",
                $"It is on Haki's {category.ToString().ToLowerInvariant()} list.",
                "Switch that list off in Settings, Privacy, if this is wrong.");
        }

        return null;
    }

    /// <summary>Shows a refusal in the browse view as a plain Haki page, and logs it.</summary>
    private void ShowHakiMessage(ToolMessage message)
    {
        Report(message);
        if (_core is null)
        {
            return;
        }

        string Encode(string text) => WebUtility.HtmlEncode(text);
        string html =
            "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Haki</title>"
            + "<style>body{font-family:Segoe UI,sans-serif;background:#0b1020;color:#e8ecf4;display:flex;"
            + "align-items:center;justify-content:center;height:100vh;margin:0}"
            + "div{max-width:36rem;padding:1.5rem 2rem;border:1px solid #2a3350;border-radius:12px}"
            + "b{color:#9fb4ff}</style></head><body><div>"
            + $"<p><b>{Encode(message.What)}:</b> {Encode(message.State)}.</p>"
            + $"<p>{Encode(message.Reason)}</p>"
            + $"<p>Next: {Encode(message.Next)}</p>"
            + "</div></body></html>";
        // Posted, not run here: this can be called from inside NavigationStarting, which must return first.
        CoreWebView2 core = _core;
        _view?.Dispatcher.BeginInvoke(() =>
        {
            _showingHakiMessage = true;
            core.NavigateToString(html);
        });
    }

    private CoreWebView2WebResourceResponse Refused()
    {
        return _environment!.CreateWebResourceResponse(null, 403, "Blocked by Haki", "Content-Type: text/plain");
    }

    private void Report(ToolMessage? message)
    {
        if (message is not null)
        {
            Reported?.Invoke(message);
        }
    }
}
