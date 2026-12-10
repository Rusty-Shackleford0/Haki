using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Haki.Browse;
using Haki.Bridge;
using Haki.Contracts;
using Haki.Dink;
using Haki.Feeds;
using Haki.Links;
using Haki.Packages;
using Haki.Powered;
using Haki.Settings;

namespace Haki.Shell;

/// <summary>
/// Host entry and composition root, process P1. Owns the single instance gate, builds every process once,
/// connects them to the window, and clears the browse view's cookies and site data on close (H-02 R7).
/// From Drop 2 it also builds the feed processes, maps thumbs.haki.local, starts the feed scheduler, and fills
/// the Memes drop down. From Drop 3 (Haki Suite 1.0) it builds the tool registry, importer and icon reader,
/// fills Haki Powered from the registry with each tool's icon, and opens the tool page. From 1.2 it builds the package
/// parts ported from Installer 1.4 (P32 to P36, P40), whose Apply imports through the bridge on the window's thread
/// (D8R6), and the DINKTv parts (P37, P38): the DINKTv drop down, Haki Desktop\Dink TV made once when missing, and the
/// two read only host mappings for the DINKTv page.
/// </summary>
public partial class App : Application
{
    /// <summary>The name of the single instance gate, so Haki never shares one with a tool.</summary>
    public const string AppName = "Haki";

    private SingleInstanceGate? _gate;
    private BrowseView? _browse;
    private bool _browseCleared;
    private FeedFetcher? _fetcher;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _gate = new SingleInstanceGate(AppName);
        if (!_gate.IsFirst)
        {
            // Already running: ask the first copy to come forward, then leave.
            _gate.SignalFirst();
            _gate.Dispose();
            Shutdown();
            return;
        }

        string dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);

        var store = new SettingsStore(Path.Combine(dataFolder, "haki-settings.json"));
        ToolMessage? settingsProblem = store.Load();

        var manifest = new ToolManifest();
        var manifestProblems = manifest.Load(Beside("haki-tools.json"));

        // Drop 3: the manifest's tools plus the registered ones, one list in display name order (H-01 11.2).
        var registry = new ToolRegistry(Path.Combine(dataFolder, "tools-registered.json"));
        var registryProblems = registry.Load(manifest.Tools);

        // 1.1: the drop folders, found by place from where Haki runs (D6-01 6.2), and the Uninstaller's removal notes.
        // Run from its bin folder, Haki's working folder is kept out of every tool root too (check 7, operator 00:55).
        var dropFolders = new DropFolderReader(AppContext.BaseDirectory);
        var notes = new RemovalNotes();
        var keepOut = new List<string> { AppContext.BaseDirectory, ProjectFolder(), dataFolder };
        if (dropFolders.WorkingFolder is not null)
        {
            keepOut.Add(dropFolders.WorkingFolder);
        }

        var importer = new ToolImporter(registry, keepOut);
        var icons = new ToolIconReader();

        var blocklist = new BlocklistFilter();
        var listProblems = blocklist.Load(Beside("Blocklists"));
        blocklist.Apply(store.Current);
        store.Changed += blocklist.Apply;

        // Drop 2: feeds, tiles, reading history, thumbnails and the Memes links.
        DateTimeOffset started = DateTimeOffset.Now;
        var catalog = new FeedCatalog();
        var catalogProblems = catalog.Load(Beside("haki-feeds.json"));
        var links = new LinkMenu();
        var linkProblems = links.Load(Beside("haki-links.json"));
        _fetcher = new FeedFetcher();
        var feedItems = new FeedItemStore(Path.Combine(dataFolder, "feed-items.json"));
        ToolMessage? itemsProblem = feedItems.Load(started);
        var history = new ReadingHistory(Path.Combine(dataFolder, "history.json"));
        ToolMessage? historyProblem = history.Load(started);
        var thumbs = new ThumbnailCache(Path.Combine(dataFolder, "Thumbs"), _fetcher);
        thumbs.Prune(started);
        var scheduler = new FeedScheduler(catalog, _fetcher, new FeedReader(), feedItems, thumbs, store);

        var fingerprint = new ToolFingerprint();
        var launcher = new ToolLauncher(fingerprint);

        var window = new MainWindow();
        MainWindow = window;

        // 1.2: the Haki Desktop Haki runs from, found by place (D8-01 2), the package parts (D8B1) and DINKTv (D8-01 4).
        var place = new HakiDesktopPlace(AppContext.BaseDirectory);
        var packagePreflight = new PreflightChecker();
        var packageReader = new PackageReader(place, fingerprint, new ProgramGuard(), new UninstallerGuard(), new InstallerGuard());
        HakiBridge? importInto = null;
        var packageRunner = new PackageRunner(
            packageReader,
            new PackageUnpacker(),
            fingerprint,
            new RegistrationWriter(),
            new ShortcutMaker(),
            packagePreflight,
            path => Dispatcher.InvokeAsync(() => importInto is null
                ? Task.FromResult<ToolMessage?>(new ToolMessage("Haki", "not imported", "Haki is not ready to import yet.", "Drop the package again."))
                : importInto.ImportAppliedAsync(path)).Task.Unwrap(),
            Path.Combine(dataFolder, "package-log.txt"));
        var packagePicker = new PackagePicker(window);
        var dinkCatalog = new DinkTvCatalog(Beside("DinkTV"));
        var dinkProblems = dinkCatalog.Load();
        var dinkLibrary = new DinkTvLibrary(place);

        var permissions = new SitePermissions(store, (site, kind) => PermissionPrompt.AskAsync(window, site, kind));
        permissions.Prune(DateTimeOffset.Now);
        var downloads = new BrowseDownloads((name, source) => ConfirmDownload(window, name, source));
        var browse = new BrowseView(new BrowseGuard(), blocklist, new CookiePolicy(), permissions, downloads, store);
        _browse = browse;
        var bridge = new HakiBridge(store, registry, importer, icons, fingerprint, launcher, browse, permissions, blocklist);
        bridge.AttachDropFolders(dropFolders, notes);
        bridge.AttachPackages(packageReader, packageRunner, packagePreflight, packagePicker.Pick);
        bridge.AttachDinkTv(dinkCatalog, dinkProblems, dinkLibrary);
        importInto = bridge;

        // Problems found while loading wait in the bridge until a Haki page can show them.
        if (settingsProblem is not null)
        {
            bridge.Report(settingsProblem);
        }

        foreach (ToolMessage problem in manifestProblems.Concat(registryProblems).Concat(listProblems).Concat(catalogProblems).Concat(linkProblems).Concat(dinkProblems))
        {
            bridge.Report(problem);
        }

        foreach (ToolMessage? problem in new[] { itemsProblem, historyProblem })
        {
            if (problem is not null)
            {
                bridge.Report(problem);
            }
        }

        bridge.AttachFeeds(catalog, scheduler, feedItems, history, new TileRanker(), thumbs);
        scheduler.Reported += bridge.Report;

        browse.Reported += bridge.Report;
        permissions.Reported += bridge.Report;
        downloads.Reported += bridge.Report;
        browse.AddressChanged += window.SetAddress;
        bridge.OpenBrowse += address =>
        {
            window.ShowBrowse();
            browse.Navigate(address);
        };

        window.AddressEntered += text =>
        {
            Uri? address = SearchRouter.FromAddressBar(text, store.Current);
            if (address is not null)
            {
                browse.Navigate(address);
            }
        };
        window.NewBrowsePageRequested += () => browse.Navigate(new Uri("about:blank"));
        window.BackRequested += browse.GoBack;
        window.ForwardRequested += browse.GoForward;
        window.ReloadRequested += browse.Reload;
        window.ToolChosen += async name =>
        {
            ToolMessage? problem = await bridge.LaunchAsync(name);
            if (problem is not null)
            {
                MessageBox.Show(window, ToolText(problem), "Haki Powered", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        void FillPowered()
        {
            // 1.1: a tool with Enabled off is left out of Haki Powered (D6-01 6.1, D6-03 P2).
            window.SetTools(registry.EnabledTools(store.Current)
                .Select(tool => (tool.Name, (ImageSource?)icons.Read(tool, ToolManifest.RootFor(tool, store.Current)).Frames.Menu))
                .ToArray());
        }

        FillPowered();
        registry.Changed += () =>
        {
            FillPowered();
            bridge.PushState();
        };
        store.Changed += _ => FillPowered();
        window.ToolPageRequested += window.ShowToolPage;
        bridge.OpenToolPage += window.ShowToolPage;
        window.SetLinks(links.Links);
        window.LinkChosen += address =>
        {
            if (Uri.TryCreate(address, UriKind.Absolute, out Uri? link))
            {
                window.ShowBrowse();
                browse.Navigate(link);
            }
        };
        window.SetDinkTvCards(dinkCatalog.Cards);
        window.DinkTvChosen += window.ShowDinkTv;
        window.Closing += OnWindowClosing;

        _gate.ShowRequested += (_, _) => Dispatcher.Invoke(() =>
        {
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }

            window.Activate();
        });

        // Settings on a first start, the landing page after that (H-01 section 8).
        if (store.Current.FirstStartDone)
        {
            window.ShowLanding();
        }
        else
        {
            window.ShowSettings();
        }

        window.Show();

        if (!await window.InitializePagesAsync(Path.Combine(dataFolder, "Pages")) || window.PagesCore is null)
        {
            return;
        }

        // Thumbnails reach the landing page only from their own host, mapped to the cache folder (H-02 R18).
        Directory.CreateDirectory(thumbs.Folder);
        window.PagesCore.SetVirtualHostNameToFolderMapping(ThumbnailCache.Host, thumbs.Folder, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
        bridge.Attach(window.PagesCore);

        // 1.2: the DINKTv art and videos reach the page only through these two read only mappings (D8B9, D8R8).
        // Haki Desktop\Dink TV is made here once when it is missing, the one DINKTv write (D8-01 section 3).
        ToolMessage? artMapped = window.MapReadOnly(DinkTvCatalog.ArtHost, dinkCatalog.Folder);
        if (artMapped is not null)
        {
            bridge.Report(artMapped);
        }

        if (dinkLibrary.Folder is not null && dinkLibrary.EnsureFolder() is null)
        {
            ToolMessage? videosMapped = window.MapReadOnly(DinkTvLibrary.VideoHost, dinkLibrary.Folder);
            if (videosMapped is not null)
            {
                bridge.Report(videosMapped);
            }
        }

        window.PagesCore.NavigationCompleted += (_, _) => bridge.PushState();
        await browse.InitializeAsync(window.BrowseControl, Path.Combine(dataFolder, "Browse"));

        // The blocked count reaches the page at most once every 2 seconds, not once per refused request.
        bool countChanged = false;
        browse.BlockedCountChanged += () => countChanged = true;
        var countTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        countTimer.Tick += (_, _) =>
        {
            if (countChanged)
            {
                countChanged = false;
                bridge.PushState();
            }
        };
        countTimer.Start();

        // 25 day site permissions, reading history and thumbnails are checked at start (above) and every hour.
        var pruneTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        pruneTimer.Tick += (_, _) =>
        {
            DateTimeOffset now = DateTimeOffset.Now;
            permissions.Prune(now);
            if (history.Prune(now))
            {
                ToolMessage? saved = history.Save();
                if (saved is not null)
                {
                    bridge.Report(saved);
                }
            }

            thumbs.Prune(now);
            bridge.PushState();
        };
        pruneTimer.Start();

        // 1.1: the drop folders are read once at start; after that on Check for new and when the Haki Powered tab opens.
        await bridge.ReadDropFoldersAsync();

        // Feeds: fetched now, then at the operator's tempo (H-01 9.2).
        scheduler.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _fetcher?.Dispose();
        _gate?.Dispose();
        base.OnExit(e);
    }

    /// <summary>
    /// Holds the close once to clear the browse view's cookies and site data, then closes. If clearing
    /// fails, Haki still closes; the next start clears again.
    /// </summary>
    private async void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_browseCleared || _browse is null || sender is not Window window)
        {
            return;
        }

        e.Cancel = true;
        _browseCleared = true;
        await _browse.ClearDataAsync();
        window.Close();
    }

    /// <summary>
    /// A file or folder beside Haki. Running from the project's publish folder, the project's own copy is
    /// used, the same rule the pages follow, so editing the project's copy is all an update needs.
    /// </summary>
    private static string ProjectFolder()
    {
        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
    }

    private static string Beside(string name)
    {
        string project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", name));
        return File.Exists(project) || Directory.Exists(project) ? project : Path.Combine(AppContext.BaseDirectory, name);
    }

    /// <summary>Asks before each download. Queued, so the WebView2 event that asked has returned first.</summary>
    private static Task<bool> ConfirmDownload(Window owner, string name, string source)
    {
        return owner.Dispatcher.InvokeAsync(() => MessageBox.Show(
            owner,
            $"Download {name} from {source} to your Downloads folder?",
            "Haki: download",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes).Task;
    }

    private static string ToolText(ToolMessage message)
    {
        return $"{message.What}: {message.State}. {message.Reason} Next: {message.Next}";
    }
}
