using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Haki.Contracts;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Haki.Shell;

/// <summary>
/// The Haki Suite window, process P2: one bottom bar with the Haki, Haki Powered, Memes and, from 1.2, DINKTv drop downs and, while
/// browsing, the address controls; and two views,
/// one for Haki's own pages at https://haki.local and one for the browse view. Shows one at a time.
/// The Haki pages view keeps the UIUX template's guards: its own host only, no popups, no permissions,
/// no DevTools. The browse view is set up by BrowseView (P8), never here.
/// </summary>
public partial class MainWindow : Window
{
    private const string HostName = "haki.local";
    private const string LandingPage = "haki-landing.html";
    private const string SettingsPage = "haki-settings.html";
    private const string ToolsPage = "haki-tools.html";
    private const string DinkTvPage = "haki-dinktv.html";
    private const double NoIconOpacity = 0.45;

    private string _siteFolder = string.Empty;
    private bool _pagesReady;
    private string? _pendingPage;
    private string? _pendingFragment;

    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>Raised with the text typed in the address bar when the operator presses Enter or Go.</summary>
    public event Action<string>? AddressEntered;

    /// <summary>Raised by New browse page.</summary>
    public event Action? NewBrowsePageRequested;

    public event Action? BackRequested;

    public event Action? ForwardRequested;

    public event Action? ReloadRequested;

    /// <summary>Raised with the tool's display name when it is picked from Haki Powered.</summary>
    public event Action<string>? ToolChosen;

    /// <summary>Raised by Tool page at the top of Haki Powered (Drop 3).</summary>
    public event Action? ToolPageRequested;

    /// <summary>Raised with the address of a link picked from the Memes drop down (Drop 2).</summary>
    public event Action<string>? LinkChosen;

    /// <summary>Raised when the DINKTv page should open (1.2): with a card's id, or null for All of DINKTv.</summary>
    public event Action<string?>? DinkTvChosen;

    /// <summary>The browse view's control, for BrowseView to set up.</summary>
    public WebView2 BrowseControl => Browse;

    /// <summary>The Haki pages view, for the Haki bridge. Null until InitializePagesAsync has finished.</summary>
    public CoreWebView2? PagesCore => _pagesReady ? Pages.CoreWebView2 : null;

    /// <summary>
    /// Creates the Haki pages environment in its own data folder (H-02 R4), maps https://haki.local to the
    /// wwwroot folder and sets the guards. False, with a message box, when the WebView2 Runtime is missing.
    /// </summary>
    public async Task<bool> InitializePagesAsync(string dataFolder)
    {
        try
        {
            _siteFolder = ResolveSiteFolder();
            var environment = await CoreWebView2Environment.CreateAsync(null, dataFolder);
            await Pages.EnsureCoreWebView2Async(environment);

            CoreWebView2 core = Pages.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(HostName, _siteFolder, CoreWebView2HostResourceAccessKind.Allow);
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = true;
            core.NavigationStarting += OnPagesNavigationStarting;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            _pagesReady = true;

            if (_pendingPage is not null)
            {
                NavigatePages(_pendingPage, _pendingFragment);
                _pendingPage = null;
                _pendingFragment = null;
            }

            return true;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this,
                "Haki: not started. The Microsoft Edge WebView2 Runtime is not installed. Next: install the Evergreen runtime from Microsoft, then start Haki again.",
                Title, MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
            return false;
        }
    }

    /// <summary>Shows the landing page: the wordmark and the search bar.</summary>
    public void ShowLanding()
    {
        ShowPage(LandingPage);
    }

    /// <summary>Shows Settings.</summary>
    public void ShowSettings()
    {
        ShowPage(SettingsPage);
    }

    /// <summary>Shows the tool page: one card per Haki Powered tool (Drop 3).</summary>
    public void ShowToolPage()
    {
        ShowPage(ToolsPage);
    }

    /// <summary>Shows the DINKTv page (1.2), opened at one card when an id is given.</summary>
    public void ShowDinkTv(string? cardId)
    {
        ShowPage(DinkTvPage, cardId is null ? null : "card-" + cardId);
    }

    /// <summary>
    /// Maps one more host to a folder on this machine, read only, for the Haki pages (1.2): dinktv.local to
    /// Haki Desktop\Dink TV for the videos, dinktv-art.local to DinkTV beside Haki.exe for the art (D8B9, D8R8).
    /// A mapping serves files only; nothing can be written through it. Null when mapped, else why not.
    /// </summary>
    public ToolMessage? MapReadOnly(string host, string folder)
    {
        if (!_pagesReady || !Directory.Exists(folder))
        {
            return new ToolMessage("DINKTv", "not mapped", $"{folder} is not there for {host}.", "Check the folder, then start Haki again.");
        }

        try
        {
            Pages.CoreWebView2.SetVirtualHostNameToFolderMapping(host, folder, CoreWebView2HostResourceAccessKind.Allow);
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return new ToolMessage("DINKTv", "not mapped", $"{host} could not be mapped to {folder} ({ex.Message}).", "Start Haki again.");
        }
    }

    /// <summary>
    /// Fills the DINKTv drop down (1.2, D8-01 4.1): All of DINKTv first, then one item per card in dinktv.json, in file
    /// order. Each opens the DINKTv page at that card.
    /// </summary>
    public void SetDinkTvCards(IReadOnlyList<DinkTvCard> cards)
    {
        DinkTvMenu.Items.Clear();
        var all = new MenuItem { Header = "All of DINKTv", Style = BarItemStyle() };
        all.Click += OnAllDinkTvClick;
        DinkTvMenu.Items.Add(all);
        if (cards.Count == 0)
        {
            return;
        }

        DinkTvMenu.Items.Add(new Separator { Style = (Style)FindResource("BarSeparatorStyle") });
        foreach (DinkTvCard card in cards)
        {
            // The title is shown as plain text: an underscore in it is not taken as an access key.
            var item = new MenuItem { Header = new TextBlock { Text = card.Title }, Style = BarItemStyle() };
            string id = card.Id;
            item.Click += (_, _) => DinkTvChosen?.Invoke(id);
            DinkTvMenu.Items.Add(item);
        }
    }

    /// <summary>Shows the browse view and the address bar.</summary>
    public void ShowBrowse()
    {
        Pages.Visibility = Visibility.Collapsed;
        Browse.Visibility = Visibility.Visible;
        AddressRow.Visibility = Visibility.Visible;
    }

    /// <summary>Puts the browse view's address in the bar, unless the operator is typing there.</summary>
    public void SetAddress(string address)
    {
        if (!AddressBox.IsKeyboardFocusWithin)
        {
            AddressBox.Text = address;
        }
    }

    /// <summary>Fills the Haki Powered drop down by name alone, every tool showing Haki.ico dimmed.</summary>
    public void SetTools(IReadOnlyList<string> names)
    {
        var tools = new List<(string Name, ImageSource? Icon)>();
        foreach (string name in names)
        {
            tools.Add((name, null));
        }

        SetTools(tools);
    }

    /// <summary>
    /// Fills the Haki Powered drop down (Drop 3): Tool page first, then one item per tool in the order given,
    /// which is display name order from the tool registry (P26). Each item shows the tool's own 16 px icon,
    /// or Haki.ico dimmed when it has none.
    /// </summary>
    public void SetTools(IReadOnlyList<(string Name, ImageSource? Icon)> tools)
    {
        PoweredMenu.Items.Clear();
        var toolPage = new MenuItem { Header = "_Tool page", Style = BarItemStyle() };
        toolPage.Click += OnToolPageClick;
        PoweredMenu.Items.Add(toolPage);
        PoweredMenu.Items.Add(new Separator { Style = (Style)FindResource("BarSeparatorStyle") });
        if (tools.Count == 0)
        {
            PoweredMenu.Items.Add(new MenuItem { Header = "No tools listed", IsEnabled = false, Style = BarItemStyle() });
            return;
        }

        foreach ((string name, ImageSource? icon) in tools)
        {
            var item = new MenuItem { Header = ToolHeader(name, icon), Style = BarItemStyle() };
            item.Click += (_, _) => ToolChosen?.Invoke(name);
            PoweredMenu.Items.Add(item);
        }
    }

    /// <summary>Fills the Memes drop down from haki-links.json, one item per link, in file order (Drop 2).</summary>
    public void SetLinks(IReadOnlyList<LinkEntry> links)
    {
        MemesMenu.Items.Clear();
        if (links.Count == 0)
        {
            MemesMenu.Items.Add(new MenuItem { Header = "No links listed", IsEnabled = false, Style = BarItemStyle() });
            return;
        }

        foreach (LinkEntry link in links)
        {
            // The label is shown as plain text: an underscore in a label is not taken as an access key.
            var item = new MenuItem { Header = new TextBlock { Text = link.Label }, Style = BarItemStyle() };
            item.Click += (_, _) => LinkChosen?.Invoke(link.Address);
            MemesMenu.Items.Add(item);
        }
    }

    private Style BarItemStyle()
    {
        return (Style)FindResource("BarMenuItemStyle");
    }

    /// <summary>
    /// The icon and the name side by side. The name is plain text, so an underscore in a tool's name is not
    /// taken as an access key.
    /// </summary>
    private static StackPanel ToolHeader(string name, ImageSource? icon)
    {
        var image = new Image
        {
            Source = icon ?? HakiIcon(),
            Width = 16,
            Height = 16,
            Margin = new Thickness(0, 0, 8, 0),
            Opacity = icon is null ? NoIconOpacity : 1.0,
            VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(image);
        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    /// <summary>Haki.ico from the program's own resources, shown dimmed for a tool with no icon.</summary>
    private static ImageSource HakiIcon()
    {
        return BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Haki.ico", UriKind.Absolute));
    }

    /// <summary>Opens a drop down above the button that owns it.</summary>
    private static void OpenAbove(ContextMenu menu, object sender)
    {
        menu.PlacementTarget = sender as UIElement;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }

    private void OnHakiMenuClick(object sender, RoutedEventArgs e)
    {
        OpenAbove(HakiMenu, sender);
    }

    private void OnPoweredMenuClick(object sender, RoutedEventArgs e)
    {
        OpenAbove(PoweredMenu, sender);
    }

    private void OnMemesMenuClick(object sender, RoutedEventArgs e)
    {
        OpenAbove(MemesMenu, sender);
    }

    private void OnDinkTvMenuClick(object sender, RoutedEventArgs e)
    {
        OpenAbove(DinkTvMenu, sender);
    }

    private void OnAllDinkTvClick(object sender, RoutedEventArgs e)
    {
        DinkTvChosen?.Invoke(null);
    }

    private void OnToolPageClick(object sender, RoutedEventArgs e)
    {
        ToolPageRequested?.Invoke();
    }

    private void ShowPage(string page, string? fragment = null)
    {
        AddressRow.Visibility = Visibility.Collapsed;
        Browse.Visibility = Visibility.Collapsed;
        Pages.Visibility = Visibility.Visible;
        if (_pagesReady)
        {
            NavigatePages(page, fragment);
        }
        else
        {
            _pendingPage = page;
            _pendingFragment = fragment;
        }
    }

    /// <summary>A fresh address whenever the page file changes, so an updated page never comes from the cache.</summary>
    private void NavigatePages(string page, string? fragment = null)
    {
        string file = Path.Combine(_siteFolder, page);
        long stamp = File.Exists(file) ? File.GetLastWriteTimeUtc(file).Ticks : 0;
        string mark = fragment is null ? string.Empty : "#" + fragment;
        Pages.CoreWebView2.Navigate($"https://{HostName}/{page}?v={stamp.ToString(CultureInfo.InvariantCulture)}{mark}");
    }

    /// <summary>
    /// Running from the project's publish folder, the pages are read from the project's own wwwroot,
    /// so saving an updated page there is all an update needs. Otherwise the copy beside the exe is used.
    /// </summary>
    private static string ResolveSiteFolder()
    {
        string own = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        string project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "wwwroot"));
        return File.Exists(Path.Combine(project, LandingPage)) ? project : own;
    }

    /// <summary>The Haki pages view only ever shows Haki's own pages. Blob addresses are the Data card's exports.</summary>
    private void OnPagesNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        bool own = e.Uri.StartsWith("https://" + HostName + "/", StringComparison.OrdinalIgnoreCase);
        bool export = e.Uri.StartsWith("blob:https://" + HostName + "/", StringComparison.OrdinalIgnoreCase);
        if (!own && !export)
        {
            e.Cancel = true;
        }
    }

    private void OnLandingClick(object sender, RoutedEventArgs e)
    {
        ShowLanding();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        ShowSettings();
    }

    private void OnNewBrowseClick(object sender, RoutedEventArgs e)
    {
        ShowBrowse();
        AddressBox.Clear();
        AddressBox.Focus();
        NewBrowsePageRequested?.Invoke();
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        BackRequested?.Invoke();
    }

    private void OnForwardClick(object sender, RoutedEventArgs e)
    {
        ForwardRequested?.Invoke();
    }

    private void OnReloadClick(object sender, RoutedEventArgs e)
    {
        ReloadRequested?.Invoke();
    }

    private void OnGoClick(object sender, RoutedEventArgs e)
    {
        SubmitAddress();
    }

    private void OnAddressKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SubmitAddress();
        }
    }

    private void SubmitAddress()
    {
        string text = AddressBox.Text.Trim();
        if (text.Length > 0)
        {
            ShowBrowse();
            AddressEntered?.Invoke(text);
        }
    }

    private void OnAboutClick(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "Haki Suite 1.1. Haki, the browser, and Haki Powered, the tools, kept like addons.",
            "About Haki Suite", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnExitClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
