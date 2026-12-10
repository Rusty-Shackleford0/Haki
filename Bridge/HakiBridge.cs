using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Haki.Browse;
using Haki.Contracts;
using Haki.Dink;
using Haki.Feeds;
using Haki.Packages;
using Haki.Powered;
using Haki.Settings;
using Microsoft.Web.WebView2.Core;

namespace Haki.Bridge;

/// <summary>
/// The only line between Haki's pages and C#. Process P14 (H-02 R6).
/// Accepts the fixed message list from https://haki.local only; anything else is dropped and logged.
/// Sends HakiPageState back to the same view. Never attached to the browse view.
/// From Drop 3 the tools come from the tool registry (P26), with imports by the tool importer (P27) and
/// card icons from the tool icon reader (P28).
/// From 1.1 the Haki Powered tab is an addon manager: the drop folder reader (P30) and the removal notes (P31) are
/// attached after construction, as the feeds are, and the bridge answers CheckForNew to DropFiles (D6-03 P14).
/// From 1.2 tool packages (D8-01 2) and DINKTv (D8-01 4) are attached the same way. DropPackage takes the zip's path only
/// from the file object WebView2 hands over, never from page text; ChoosePackage from the file picker (P40). The card is
/// read off the window's thread by the package reader (P32) and its needs by the pre-flight checker (P35); ApplyPackage
/// and CancelPackage act only on the card shown, by its id, and an Apply runs in the package runner (P34), whose import
/// step comes back here, to the window's thread, through ImportAppliedAsync (D8R6). ReadDinkTv lists the Dink TV folder
/// through the video library (P38) with the cards from the catalog (P37).
/// </summary>
public sealed class HakiBridge
{
    private const string HakiHost = "haki.local";

    private readonly SettingsStore _store;
    private readonly ToolRegistry _registry;
    private readonly ToolImporter _importer;
    private readonly ToolIconReader _icons;
    private readonly ToolFingerprint _fingerprint;
    private readonly ToolLauncher _launcher;
    private readonly BrowseView _browse;
    private readonly SitePermissions _permissions;
    private readonly BlocklistFilter _blocklist;
    private readonly Dictionary<string, FingerprintResult> _checks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _checkedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _iconReported = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ToolMessage> _pending = new();

    private CoreWebView2? _core;

    // Drop 2: the feed processes, attached after construction so Drop 1's composition still compiles.
    private FeedCatalog? _catalog;
    private FeedScheduler? _scheduler;
    private FeedItemStore? _items;
    private ReadingHistory? _history;
    private TileRanker? _ranker;
    private ThumbnailCache? _thumbs;
    private TileCategory? _showMe;
    private IReadOnlyList<Tile> _lastTiles = Array.Empty<Tile>();

    // 1.1: the drop folders and removal notes, attached after construction so the 1.0 composition still compiles.
    private DropFolderReader? _reader;
    private RemovalNotes? _notes;
    private IReadOnlyList<FoundFile> _found = Array.Empty<FoundFile>();
    private IReadOnlyList<string> _foldersRead = Array.Empty<string>();
    private DateTimeOffset? _lastReadAt;

    // 1.2: tool packages and DINKTv, attached after construction so the 1.1 composition still compiles.
    private PackageReader? _packages;
    private PackageRunner? _packageRunner;
    private PreflightChecker? _packagePreflight;
    private Func<string?, string?>? _pickPackage;
    private SynchronizationContext? _ui;
    private PackageReading? _package;
    private int _packageSerial;
    private string? _packageFolder;
    private DinkTvCatalog? _dinkCatalog;
    private DinkTvLibrary? _dinkLibrary;
    private IReadOnlyList<ToolMessage> _dinkCatalogProblems = Array.Empty<ToolMessage>();
    private DinkTvState? _dinkState;

    public HakiBridge(
        SettingsStore store,
        ToolRegistry registry,
        ToolImporter importer,
        ToolIconReader icons,
        ToolFingerprint fingerprint,
        ToolLauncher launcher,
        BrowseView browse,
        SitePermissions permissions,
        BlocklistFilter blocklist)
    {
        _store = store;
        _registry = registry;
        _importer = importer;
        _icons = icons;
        _fingerprint = fingerprint;
        _launcher = launcher;
        _browse = browse;
        _permissions = permissions;
        _blocklist = blocklist;
    }

    /// <summary>Raised with an address the browse view should open, from a landing page search.</summary>
    public event Action<Uri>? OpenBrowse;

    /// <summary>Raised when a Haki page asks for the tool page (Drop 3).</summary>
    public event Action? OpenToolPage;

    /// <summary>
    /// Drop 2: gives the bridge the feed processes. Until this is called the pages get no tiles. A refresh clears
    /// Show me, which lasts until the next refresh (H-01 9.3a).
    /// </summary>
    public void AttachFeeds(FeedCatalog catalog, FeedScheduler scheduler, FeedItemStore items, ReadingHistory history, TileRanker ranker, ThumbnailCache thumbs)
    {
        _catalog = catalog;
        _scheduler = scheduler;
        _items = items;
        _history = history;
        _ranker = ranker;
        _thumbs = thumbs;
        scheduler.Refreshed += () =>
        {
            _showMe = null;
            PushState();
        };
    }

    /// <summary>
    /// 1.1: gives the bridge the drop folder reader (P30) and the removal notes (P31). Until this is called the addon
    /// list shows only the listed tools and the 1.1 messages answer that they are not ready.
    /// </summary>
    public void AttachDropFolders(DropFolderReader reader, RemovalNotes notes)
    {
        _reader = reader;
        _notes = notes;
    }

    /// <summary>
    /// 1.2: gives the bridge the package reader (P32), runner (P34), the package's own pre-flight checker (P35) and the
    /// file picker (P40). Called on the window's thread, whose context the runner's changes are posted back to.
    /// </summary>
    public void AttachPackages(PackageReader reader, PackageRunner runner, PreflightChecker preflight, Func<string?, string?> pickPackage)
    {
        _packages = reader;
        _packageRunner = runner;
        _packagePreflight = preflight;
        _pickPackage = pickPackage;
        _ui = SynchronizationContext.Current;
        runner.Changed += () => Post(OnPackageRunChanged);
    }

    /// <summary>1.2: gives the bridge the DINKTv catalog (P37), loaded at start with its problems, and the video library (P38).</summary>
    public void AttachDinkTv(DinkTvCatalog catalog, IReadOnlyList<ToolMessage> catalogProblems, DinkTvLibrary library)
    {
        _dinkCatalog = catalog;
        _dinkCatalogProblems = catalogProblems;
        _dinkLibrary = library;
    }

    /// <summary>
    /// The import step of a package Apply (D8R6), on the window's thread: imports the registration the Apply just wrote
    /// with every H-01 11.2 check, checks the tool's fingerprint so it shows Matched with no second click, then reads the
    /// drop folders again, which sets aside an earlier removal note for the tool. Null when it registered, else why not.
    /// </summary>
    public async Task<ToolMessage?> ImportAppliedAsync(string registrationPath)
    {
        string fileName = Path.GetFileName(registrationPath);
        string fileText;
        try
        {
            if (new FileInfo(registrationPath).Length > ToolImporter.MaxFileBytes)
            {
                return new ToolMessage(fileName, "not imported", "The registration file is larger than 25 MB.", "Drop the package again.");
            }

            fileText = await File.ReadAllTextAsync(registrationPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ToolMessage(fileName, "not imported", $"The registration file could not be read ({ex.Message}).", "Drop the package again.");
        }

        ToolMessage? problem = await _importer.ImportAppliedAsync(fileName, fileText);
        if (problem is not null)
        {
            return problem;
        }

        string name = fileName.EndsWith(DropFolderReader.RegistrationEnding, StringComparison.OrdinalIgnoreCase)
            ? fileName[..^DropFolderReader.RegistrationEnding.Length]
            : fileName;
        ToolEntry? tool = _registry.Find(name);
        if (tool is not null)
        {
            _checks[tool.Name] = await _fingerprint.CheckAsync(tool, ToolManifest.RootFor(tool, _store.Current));
            _checkedAt[tool.Name] = DateTimeOffset.Now;
        }

        await ReadDropFoldersAsync();
        return null;
    }

    /// <summary>
    /// Reads the drop folders off the window's thread, takes the removal notes, keeps any note that went stale as set
    /// aside, then sends the state. Called at start, on Check for new, and when the Haki Powered tab opens (D6-01 6.2).
    /// </summary>
    public async Task ReadDropFoldersAsync()
    {
        if (_reader is null || _notes is null)
        {
            return;
        }

        HakiSettings settings = _store.Current;
        DropFolderReader reader = _reader;
        var (files, problems) = await Task.Run(() => reader.Read(settings));
        _found = files;
        _foldersRead = reader.FoldersFor(settings);
        _lastReadAt = DateTimeOffset.Now;
        _pending.AddRange(problems);

        IReadOnlyList<SetAsideNote> stale = _notes.Take(files, _store.Current, DateTimeOffset.Now);
        if (stale.Count > 0)
        {
            ToolMessage? saved = _store.Save(RemovalNotes.SetAside(_store.Current, stale));
            if (saved is not null)
            {
                _pending.Add(saved);
            }
        }

        PushState();
    }

    /// <summary>Starts listening to the Haki pages view.</summary>
    public void Attach(CoreWebView2 hakiPages)
    {
        _core = hakiPages;
        hakiPages.WebMessageReceived += OnWebMessageReceived;
    }

    /// <summary>
    /// Launches a tool by its display name: fingerprint check, then start. Used by the Settings page, the tool
    /// page and the Haki Powered drop down. Returns the tool message when it did not start, after reporting it.
    /// </summary>
    public async Task<ToolMessage?> LaunchAsync(string name)
    {
        ToolEntry? tool = _registry.Find(name);
        if (tool is null)
        {
            var missing = new ToolMessage(name, "not started", "It is not in Haki Powered.", "Add it in Settings, Haki Powered, Add or update a tool.");
            Report(missing);
            return missing;
        }

        var (check, problem) = await _launcher.LaunchAsync(tool, ToolManifest.RootFor(tool, _store.Current));
        _checks[tool.Name] = check;
        _checkedAt[tool.Name] = DateTimeOffset.Now;
        if (problem is null)
        {
            PushState();
        }
        else
        {
            Report(problem);
        }

        return problem;
    }

    /// <summary>Queues a tool message for the Activity log and sends the state.</summary>
    public void Report(ToolMessage message)
    {
        _pending.Add(message);
        PushState();
    }

    /// <summary>Sends the current state to the Haki page showing now, with any queued messages.</summary>
    public void PushState()
    {
        if (_core is null || !IsHakiPage(_core.Source))
        {
            return;
        }

        var state = new HakiPageState(
            _store.Current,
            _registry.Tools,
            new Dictionary<string, FingerprintResult>(_checks, StringComparer.OrdinalIgnoreCase),
            _blocklist.BlockedCount,
            _pending.ToArray(),
            Cards: Cards(),
            Imports: _importer.Reports,
            Addons: Addons(),
            Patches: Patches(),
            Notes: _notes?.Cards is { Count: > 0 } notes ? notes : null,
            DropFoldersInUse: _foldersRead,
            LastReadAt: _lastReadAt,
            Package: _package?.Card,
            PackageRun: _packageRunner?.Current,
            DinkTv: _dinkState);
        if (_catalog is not null && _scheduler is not null && _items is not null && _history is not null && _ranker is not null && _thumbs is not null)
        {
            DateTimeOffset now = DateTimeOffset.Now;
            HakiSettings settings = _store.Current;
            var off = new HashSet<string>(settings.SourcesOff ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var active = new HashSet<string>(_catalog.Sources.Select(source => source.Name).Where(name => !off.Contains(name)), StringComparer.OrdinalIgnoreCase);
            TileRanker.Ranking ranking = _ranker.Rank(settings, _items.Items, _history.Entries, active, _showMe, _thumbs.AddressFor, now);
            _lastTiles = ranking.Tiles;
            var (bytes, oldest) = _thumbs.Stats();
            state = state with
            {
                Tiles = ranking.Tiles,
                Feeds = _scheduler.Statuses,
                ThumbCacheBytes = bytes,
                ThumbOldest = oldest,
                Stage = ranking.Stage,
                Weights = ranking.Weights,
                Push = ranking.Push,
            };
        }

        _pending.Clear();
        _core.PostWebMessageAsJson(JsonSerializer.Serialize(state, SettingsStore.Json));
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (!IsHakiPage(args.Source))
        {
            Report(new ToolMessage("Haki bridge", "message dropped", $"It came from {args.Source}, not a Haki page.", "Nothing to do."));
            return;
        }

        HakiMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<HakiMessage>(args.WebMessageAsJson, SettingsStore.Json);
        }
        catch (JsonException ex)
        {
            Report(new ToolMessage("Haki bridge", "message dropped", $"It is not one Haki knows ({ex.Message}).", "Nothing to do."));
            return;
        }

        if (message is null || !Enum.IsDefined(message.Kind))
        {
            Report(new ToolMessage("Haki bridge", "message dropped", "It is not one Haki knows.", "Nothing to do."));
            return;
        }

        switch (message.Kind)
        {
            case HakiMessageKind.Search:
                if (!string.IsNullOrWhiteSpace(message.Query))
                {
                    SearchEngine engine = SearchRouter.Choose(_store.Current, message.Engine);
                    OpenBrowse?.Invoke(SearchRouter.Address(engine, message.Query));
                }

                break;

            case HakiMessageKind.LaunchTool:
                await LaunchAsync(message.ToolName ?? string.Empty);
                break;

            case HakiMessageKind.SaveSettings:
                if (message.Settings is null)
                {
                    break;
                }

                // Grants are added only by the permission prompt and removed by their own messages,
                // so the page's copy of them is not taken.
                // From 1.1 the drop folders, tools off and notes set aside have their own messages, so the page's copy
                // of them is not taken either; a save that leaves them null keeps the values held.
                HakiSettings next = message.Settings with
                {
                    FirstStartDone = true,
                    KeptPermissions = _store.Current.KeptPermissions,
                    PushDismissedUntil = _store.Current.PushDismissedUntil,
                    DropFolders = _store.Current.DropFolders,
                    ToolsOff = _store.Current.ToolsOff,
                    NotesSetAside = _store.Current.NotesSetAside,
                };
                ReportOrPush(_store.Save(next));
                break;

            case HakiMessageKind.ClearBrowseData:
                ReportOrPush(await _browse.ClearDataAsync());
                break;

            case HakiMessageKind.ClearPermissions:
                _permissions.ClearAll();
                PushState();
                break;

            case HakiMessageKind.RemovePermission:
                if (message.Site is not null && message.Permission is not null)
                {
                    _permissions.Remove(message.Site, message.Permission);
                }

                PushState();
                break;

            case HakiMessageKind.CheckTools:
                await CheckToolsAsync();
                break;

            case HakiMessageKind.OpenToolPage:
                OpenToolPage?.Invoke();
                break;

            case HakiMessageKind.CheckToolImport:
                if (string.IsNullOrWhiteSpace(message.FileName) || message.FileText is null)
                {
                    Report(new ToolMessage("Tool import", "held back", "No file came with the message.", "Pick the registration file again."));
                    break;
                }

                await _importer.CheckAsync(message.FileName, message.FileText);
                PushState();
                break;

            case HakiMessageKind.ApplyToolImport:
                foreach (ToolMessage line in _importer.Apply())
                {
                    _pending.Add(line);
                }

                PushState();
                break;

            case HakiMessageKind.CancelToolImport:
                Report(_importer.Cancel());
                break;

            case HakiMessageKind.RemoveTool:
                ToolMessage? removed = _registry.Remove(message.ToolName ?? string.Empty);
                if (removed is null)
                {
                    _checks.Remove(message.ToolName ?? string.Empty);
                    _checkedAt.Remove(message.ToolName ?? string.Empty);
                }

                ReportOrPush(removed);
                break;

            case HakiMessageKind.OpenTile:
                Tile? tile = _lastTiles.FirstOrDefault(shown => shown.ItemId == message.TileId);
                if (tile is null || !Uri.TryCreate(tile.Link, UriKind.Absolute, out Uri? link))
                {
                    Report(new ToolMessage("That tile", "not opened", "It is no longer on the page.", "Pick another tile."));
                    break;
                }

                if (_history is not null)
                {
                    ToolMessage? saved = _history.Record(tile.Source, tile.Category, DateTimeOffset.Now);
                    if (saved is not null)
                    {
                        Report(saved);
                    }
                }

                OpenBrowse?.Invoke(link);
                PushState();
                break;

            case HakiMessageKind.RefreshFeeds:
                if (_scheduler is not null)
                {
                    await _scheduler.RefreshAsync();
                }

                break;

            case HakiMessageKind.ClearThumbnails:
                ReportOrPush(_thumbs?.Clear());
                break;

            case HakiMessageKind.ClearHistory:
                ToolMessage? cleared = _history?.Clear();
                _showMe = null;
                ReportOrPush(cleared ?? _store.Save(_store.Current with { PushDismissedUntil = new Dictionary<TileCategory, DateTimeOffset>() }));
                break;

            case HakiMessageKind.ShowCategory:
                _showMe = message.Category;
                PushState();
                break;

            case HakiMessageKind.DismissPush:
                if (message.Category is TileCategory dismissed)
                {
                    var until = new Dictionary<TileCategory, DateTimeOffset>(_store.Current.PushDismissedUntil ?? new Dictionary<TileCategory, DateTimeOffset>())
                    {
                        [dismissed] = DateTimeOffset.Now + TileRanker.DismissFor,
                    };
                    ReportOrPush(_store.Save(_store.Current with { PushDismissedUntil = until }));
                }

                break;

            default:
                await HandleAddonMessageAsync(message, args);
                break;
        }
    }

    /// <summary>
    /// The 1.1 messages, CheckForNew to DropFiles (D6-03 P14), and from 1.2 DropPackage to ReadDinkTv (D8-03 P14). Each acts
    /// only on what Haki itself listed. The message's arguments come along for DropPackage, whose file WebView2 hands over.
    /// </summary>
    private async Task HandleAddonMessageAsync(HakiMessage message, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_reader is null || _notes is null)
        {
            Report(new ToolMessage("Haki Powered", "not ready", "The drop folders are not attached yet.", "Start Haki again."));
            return;
        }

        switch (message.Kind)
        {
            case HakiMessageKind.CheckForNew:
                await ReadDropFoldersAsync();
                break;

            case HakiMessageKind.ImportAll:
                var fresh = _registry.Classify(_found).New
                    .Where(read => read.Reason.Length == 0 && read.File.Text is not null)
                    .Select(read => (read.File.FileName, read.File.Text!))
                    .ToArray();
                if (fresh.Length == 0)
                {
                    Report(new ToolMessage("Import all", "nothing to import", "No found registration file is waiting.", "Check for new after the installer adds a tool."));
                    break;
                }

                await _importer.CheckAllAsync(fresh);
                PushState();
                break;

            case HakiMessageKind.UpdateTool:
                string toolName = message.ToolName ?? string.Empty;
                if (!_registry.Classify(_found).Updates.TryGetValue(toolName, out ToolRegistry.FoundRegistration? update) || update.File.Text is null)
                {
                    Report(new ToolMessage(toolName.Length == 0 ? "Update" : toolName, "not updated", "No newer registration file for it is in the drop folders.", "Check for new, then try again."));
                    break;
                }

                foreach (ToolMessage line in await _importer.UpdateAsync(update.File.FileName, update.File.Text))
                {
                    _pending.Add(line);
                }

                PushState();
                break;

            case HakiMessageKind.SetToolEnabled:
                ReportOrPush(SetEnabled(message.ToolName ?? string.Empty, message.Enabled ?? true));
                break;

            case HakiMessageKind.RemoveFromNote:
            case HakiMessageKind.KeepFromNote:
                ReportOrPush(CloseNote(message.NoteKey ?? string.Empty, message.Kind == HakiMessageKind.RemoveFromNote));
                break;

            case HakiMessageKind.SetDropFolders:
                ToolMessage? folderProblem = SetDropFolders(message.DropFolders);
                if (folderProblem is not null)
                {
                    Report(folderProblem);
                    break;
                }

                await ReadDropFoldersAsync();
                break;

            case HakiMessageKind.DropFiles:
                foreach (DroppedFile file in message.Files ?? Array.Empty<DroppedFile>())
                {
                    await TakeDroppedAsync(file);
                }

                PushState();
                break;

            case HakiMessageKind.DropPackage:
                string? dropped = DroppedPath(args);
                if (dropped is null)
                {
                    Report(new ToolMessage("Tool package", "not taken", "The drop did not carry one file from this computer.", "Drop the package file itself, or press Choose package."));
                    break;
                }

                await OpenPackageAsync(dropped);
                break;

            case HakiMessageKind.ChoosePackage:
                if (PackageBusy() is ToolMessage chooseBusy)
                {
                    Report(chooseBusy);
                    break;
                }

                string? chosenPackage = _pickPackage!(_packageFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                if (chosenPackage is not null)
                {
                    await OpenPackageAsync(chosenPackage);
                }

                break;

            case HakiMessageKind.ApplyPackage:
                ApplyPackage(message.PackageId);
                break;

            case HakiMessageKind.CancelPackage:
                if (_package is null || message.PackageId != _package.Card.Id)
                {
                    Report(new ToolMessage("Tool package", "not cancelled", "That card is no longer the one shown.", "Nothing to do."));
                    break;
                }

                DropPackageCard(null);
                PushState();
                break;

            case HakiMessageKind.ReadDinkTv:
                await ReadDinkTvAsync();
                break;
        }
    }

    /// <summary>The path of the one file WebView2 handed over with the message; null for anything else. The page never names a path.</summary>
    private static string? DroppedPath(CoreWebView2WebMessageReceivedEventArgs args)
    {
        // The collection WebView2 hands over; its type is not named here, only its count and first item are read.
        var objects = args.AdditionalObjects;
        if (objects is null || objects.Count != 1 || objects[0] is not CoreWebView2File file || string.IsNullOrEmpty(file.Path))
        {
            return null;
        }

        try
        {
            string full = Path.GetFullPath(file.Path);
            return full.StartsWith(@"\\", StringComparison.Ordinal) ? null : full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Why no package may be taken or applied now, or null.</summary>
    private ToolMessage? PackageBusy()
    {
        if (_packages is null || _packageRunner is null || _packagePreflight is null || _pickPackage is null)
        {
            return new ToolMessage("Tool package", "not taken", "Haki's package parts are not ready yet.", "Wait a moment, then drop the package again.");
        }

        if (_packageRunner.Running)
        {
            return new ToolMessage("Tool package", "not taken", "A tool package is being applied.", "Wait for it to finish, then drop the package again.");
        }

        return _packagePreflight.Running
            ? new ToolMessage("Tool package", "not taken", "The last package's needs are still being checked.", "Wait a moment, then drop the package again.")
            : null;
    }

    /// <summary>Checks one package off the window's thread and shows its card; then runs its needs and finishes the checks (D7-01 3.1).</summary>
    private async Task OpenPackageAsync(string path)
    {
        if (PackageBusy() is ToolMessage busy)
        {
            Report(busy);
            return;
        }

        PackageReader packages = _packages!;
        PreflightChecker preflight = _packagePreflight!;
        int serial = ++_packageSerial;
        _packageFolder = Path.GetDirectoryName(path);
        PackageReading reading = await Task.Run(() => packages.Open(path));
        if (serial != _packageSerial)
        {
            return;
        }

        _package = reading;
        PushState();
        if (reading.Item is not null && reading.Card.Checks[(int)PackageCheck.Needs].State == PackageCheckState.Running)
        {
            if (!await preflight.RunAsync(new[] { reading.Item }))
            {
                Report(new ToolMessage("Tool package", "not checked", "Its needs could not be checked now.", "Drop the package again."));
                return;
            }

            if (serial != _packageSerial)
            {
                return;
            }

            IReadOnlyList<PreflightResult> needs = preflight.Results ?? Array.Empty<PreflightResult>();
            reading = await Task.Run(() => packages.Finish(reading, needs));
            if (serial != _packageSerial)
            {
                return;
            }

            _package = reading;
        }

        if (reading.Card.Problem is not null)
        {
            _pending.Add(reading.Card.Problem);
        }

        PushState();
    }

    private void ApplyPackage(string? id)
    {
        if (_package is null || id != _package.Card.Id)
        {
            Report(new ToolMessage("Tool package", "not applied", "That card is no longer the one shown.", "Drop the package again."));
            return;
        }

        if (PackageBusy() is ToolMessage busy)
        {
            Report(busy with { State = "not applied" });
            return;
        }

        if (!_package.Card.CanApply)
        {
            Report(_package.Card.Problem ?? new ToolMessage("Tool package", "not applied", "Its card does not offer Apply.", "Drop the package again."));
            return;
        }

        if (!_packageRunner!.Start(_package))
        {
            Report(new ToolMessage("Tool package", "not applied", "It could not be started.", "Drop the package again."));
        }
    }

    /// <summary>Takes the card away and lets any check still running for it fall silent. Nothing on disk changes.</summary>
    private void DropPackageCard(string? why)
    {
        if (_package is null)
        {
            return;
        }

        _packageSerial++;
        if (why is not null)
        {
            _pending.Add(new ToolMessage("Tool package", "card taken away", why, "Drop the package again."));
        }

        _package = null;
    }

    /// <summary>On the window's thread: once an Apply finishes, its card is done with; the run card stays.</summary>
    private void OnPackageRunChanged()
    {
        if (_packageRunner?.Current is { Done: true } && _package is not null)
        {
            DropPackageCard(null);
        }

        PushState();
    }

    private void Post(Action action)
    {
        if (_ui is null)
        {
            return;
        }

        _ui.Post(_ => action(), null);
    }

    /// <summary>Lists Haki Desktop\Dink TV off the window's thread, making it once if it is missing, and sends the state.</summary>
    private async Task ReadDinkTvAsync()
    {
        if (_dinkCatalog is null || _dinkLibrary is null)
        {
            Report(new ToolMessage("DINKTv", "not read", "Haki's DINKTv parts are not ready yet.", "Open DINKTv again in a moment."));
            return;
        }

        DinkTvCatalog catalog = _dinkCatalog;
        DinkTvLibrary library = _dinkLibrary;
        IReadOnlyList<ToolMessage> problems = _dinkCatalogProblems;
        _dinkState = await Task.Run(() => library.Read(catalog, problems));
        PushState();
    }

    private ToolMessage? SetEnabled(string name, bool enabled)
    {
        ToolEntry? tool = _registry.Find(name);
        if (tool is null)
        {
            return new ToolMessage(name.Length == 0 ? "Enabled" : name, "not changed", "It is not a tool in Haki Powered. Haki Suite itself has no switch.", "Pick a tool on the list.");
        }

        var off = new HashSet<string>(_store.Current.ToolsOff ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        if (enabled)
        {
            off.Remove(tool.Name);
        }
        else
        {
            off.Add(tool.Name);
        }

        return _store.Save(_store.Current with { ToolsOff = off.ToArray() });
    }

    private ToolMessage? CloseNote(string key, bool remove)
    {
        NoteCard? card = _notes!.FindOpen(key);
        if (card?.Note is not RemovalNote note)
        {
            return new ToolMessage("Removal note", "not acted on", "It is not an open note Haki listed.", "Check for new to list the notes again.");
        }

        ToolMessage? removed = null;
        if (remove && _registry.Find(note.Name) is ToolEntry tool)
        {
            removed = _registry.Remove(tool.Name);
            if (removed is not null)
            {
                return removed;
            }

            _checks.Remove(tool.Name);
            _checkedAt.Remove(tool.Name);
        }

        ToolMessage? saved = _store.Save(RemovalNotes.SetAside(_store.Current, note, remove ? SetAsideNote.Reason.Removed : SetAsideNote.Reason.Kept, DateTimeOffset.Now));
        if (saved is not null)
        {
            return saved;
        }

        _notes.Close(key);
        _pending.Add(new ToolMessage(
            note.Name,
            remove ? "removed from Haki" : "kept",
            remove ? "The Uninstaller removed it, and Haki has taken it off the list." : "The note is set aside; the tool stays in Haki.",
            "The note will not show again."));
        return null;
    }

    private ToolMessage? SetDropFolders(IReadOnlyList<string>? folders)
    {
        if (folders is not null)
        {
            foreach (string folder in folders)
            {
                string? problem = DropFolderReader.FolderProblem(folder);
                if (problem is not null)
                {
                    return new ToolMessage(folder, "not added", problem, "Pick another folder.");
                }
            }
        }

        // Null puts back the drop folders found by place.
        return _store.Save(_store.Current with { DropFolders = folders?.ToArray() });
    }

    private async Task TakeDroppedAsync(DroppedFile file)
    {
        string name = file.FileName ?? string.Empty;
        if (name.EndsWith(DropFolderReader.RegistrationEnding, StringComparison.OrdinalIgnoreCase) && file.FileText is not null)
        {
            await _importer.CheckDroppedAsync(name, file.FileText);
            return;
        }

        if (name.EndsWith(DropFolderReader.NoteEnding, StringComparison.OrdinalIgnoreCase) && file.FileText is not null)
        {
            _notes!.AddDropped(file, _store.Current);
            return;
        }

        _pending.Add(new ToolMessage(
            name.Length == 0 ? "A dropped file" : name,
            "refused",
            name.EndsWith(PackageManifest.FileEnding, StringComparison.OrdinalIgnoreCase)
                ? "A tool package goes on its own, as the file itself, not by name."
                : name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                    ? "Haki takes *.haki-package.zip tool packages and no other zip; a payload zip goes through the installer."
                    : "Haki takes registration files, removal notes and tool packages only. It never runs a dropped file.",
            "Drop a .haki-tool.json, a .haki-remove.json or one *.haki-package.zip."));
    }

    /// <summary>The addon list (D6-01 6.1), with each listed tool's icon; found rows show Haki.ico dimmed until imported.</summary>
    private IReadOnlyList<AddonRow> Addons()
    {
        return _registry.Rows(
            _store.Current,
            _registry.Classify(_found),
            _notes?.RemovedNames ?? Array.Empty<string>(),
            _notes?.StaleNames ?? Array.Empty<string>(),
            _checks,
            _checkedAt,
            tool => _icons.Read(tool, ToolManifest.RootFor(tool, _store.Current)).Frames.CardPng,
            HakiVersion());
    }

    /// <summary>The patch cards with each passing file's icon.</summary>
    private IReadOnlyList<PatchCard>? Patches()
    {
        return _importer.Patches?
            .Select(card => _importer.EntryFor(card.Report.FileName) is ToolEntry entry
                ? card with { IconPng = _icons.Read(entry, entry.RootFolder).Frames.CardPng }
                : card)
            .ToArray();
    }

    private static string HakiVersion()
    {
        Version? version = typeof(HakiBridge).Assembly.GetName().Version;
        return version is null ? string.Empty : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    /// <summary>Checks every Haki Powered tool's fingerprint, one at a time off the window's thread, then sends the state.</summary>
    public async Task CheckToolsAsync()
    {
        foreach (ToolEntry entry in _registry.Tools.ToArray())
        {
            _checks[entry.Name] = await _fingerprint.CheckAsync(entry, ToolManifest.RootFor(entry, _store.Current));
            _checkedAt[entry.Name] = DateTimeOffset.Now;
        }

        PushState();
    }

    /// <summary>
    /// One card per enabled tool for the tool page, in display name order. An icon that cannot be read is reported once
    /// and the card shows Haki.ico dimmed.
    /// </summary>
    private IReadOnlyList<ToolCard> Cards()
    {
        var cards = new List<ToolCard>();
        // 1.1: a tool with Enabled off is left off the tool page (D6-01 6.1).
        foreach (ToolEntry tool in _registry.EnabledTools(_store.Current))
        {
            var (icon, problem) = _icons.Read(tool, ToolManifest.RootFor(tool, _store.Current));
            if (problem is not null && _iconReported.Add(tool.Name))
            {
                _pending.Add(problem);
            }

            ToolCard.State status = ToolCard.State.NotChecked;
            string reason = string.Empty;
            if (_checks.TryGetValue(tool.Name, out FingerprintResult? check))
            {
                status = check.Outcome switch
                {
                    FingerprintResult.State.Matched => ToolCard.State.Matched,
                    FingerprintResult.State.Mismatched => ToolCard.State.Mismatched,
                    _ => ToolCard.State.Missing,
                };
                reason = check.Reason;
            }

            cards.Add(new ToolCard(
                tool.Name,
                tool.Version,
                icon.CardPng,
                status,
                tool.Source,
                _checkedAt.TryGetValue(tool.Name, out DateTimeOffset at) ? at : null,
                reason));
        }

        return cards;
    }

    private void ReportOrPush(ToolMessage? problem)
    {
        if (problem is null)
        {
            PushState();
        }
        else
        {
            Report(problem);
        }
    }

    private static bool IsHakiPage(string address)
    {
        return Uri.TryCreate(address, UriKind.Absolute, out Uri? uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.Host.Equals(HakiHost, StringComparison.OrdinalIgnoreCase);
    }
}
