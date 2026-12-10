using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Haki.Contracts;
using Haki.Settings;

namespace Haki.Feeds;

/// <summary>
/// Fetches every source at start, then at the operator's tempo, and on Refresh now. Process P20 (H-01 9.2).
/// One refresh at a time. A source that fails is reported and waits for the next scheduled fetch; it is never
/// retried in a loop (H-02 R17). Started from the window's thread, so its results land there.
/// </summary>
public sealed class FeedScheduler
{
    public const long FeedMaxBytes = 2 * 1_048_576;
    public const int ThumbnailsPerSource = 10;

    private readonly FeedCatalog _catalog;
    private readonly FeedFetcher _fetcher;
    private readonly FeedReader _reader;
    private readonly FeedItemStore _store;
    private readonly ThumbnailCache _thumbs;
    private readonly SettingsStore _settings;
    private readonly Dictionary<string, FeedStatus> _status = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _loop;
    private FeedTempo _tempo;
    private bool _running;

    public FeedScheduler(FeedCatalog catalog, FeedFetcher fetcher, FeedReader reader, FeedItemStore store, ThumbnailCache thumbs, SettingsStore settings)
    {
        _catalog = catalog;
        _fetcher = fetcher;
        _reader = reader;
        _store = store;
        _thumbs = thumbs;
        _settings = settings;
    }

    /// <summary>Raised with a tool message for a source that failed.</summary>
    public event Action<ToolMessage>? Reported;

    /// <summary>Raised after every refresh, good or not.</summary>
    public event Action? Refreshed;

    /// <summary>Every source's last fetch, in catalog order.</summary>
    public IReadOnlyList<FeedStatus> Statuses => _catalog.Sources
        .Select(source => _status.TryGetValue(source.Name, out FeedStatus? status)
            ? status
            : new FeedStatus(source.Name, null, FeedStatus.Outcome.NotYet, 0, string.Empty))
        .ToArray();

    /// <summary>Fetches now, then keeps fetching at the tempo, following tempo changes in Settings.</summary>
    public void Start()
    {
        _ = RefreshAsync();
        Restart(_settings.Current.Tempo);
        _settings.Changed += settings =>
        {
            if (settings.Tempo != _tempo)
            {
                Restart(settings.Tempo);
            }
        };
    }

    /// <summary>Fetches every source that is switched on. Does nothing if a refresh is already running.</summary>
    public async Task RefreshAsync()
    {
        if (_running)
        {
            return;
        }

        _running = true;
        try
        {
            DateTimeOffset now = DateTimeOffset.Now;
            var off = new HashSet<string>(_settings.Current.SourcesOff ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (FeedSource source in _catalog.Sources)
            {
                _status.TryGetValue(source.Name, out FeedStatus? before);
                if (off.Contains(source.Name))
                {
                    _status[source.Name] = new FeedStatus(source.Name, before?.LastFetch, FeedStatus.Outcome.Off, before?.ItemCount ?? 0, string.Empty);
                    continue;
                }

                _status[source.Name] = await FetchOneAsync(source, now);
            }

            _store.Keep(_catalog.Sources.Select(source => source.Name));
            _store.Prune(now);
            Report(_store.Save());
            _thumbs.Prune(now);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.IO.IOException)
        {
            Report(new ToolMessage("Feeds", "refresh stopped", ex.Message, "Haki tries again at the next scheduled fetch."));
        }
        finally
        {
            _running = false;
            Refreshed?.Invoke();
        }
    }

    private async Task<FeedStatus> FetchOneAsync(FeedSource source, DateTimeOffset now)
    {
        var (body, reason) = await _fetcher.GetAsync(new Uri(source.Address), source.Hosts, FeedMaxBytes);
        if (body is null)
        {
            Report(new ToolMessage(source.Name, "not fetched", reason, "Haki tries again at the next scheduled fetch."));
            return new FeedStatus(source.Name, now, FeedStatus.Outcome.Failed, 0, reason);
        }

        IReadOnlyList<FeedItem> items;
        try
        {
            items = await Task.Run(() => _reader.Read(body, source, now));
        }
        catch (Exception ex) when (ex is FormatException or XmlException)
        {
            string why = $"It could not be read as a feed ({ex.Message}).";
            Report(new ToolMessage(source.Name, "not read", why, "Check the address in haki-feeds.json."));
            return new FeedStatus(source.Name, now, FeedStatus.Outcome.Failed, 0, why);
        }

        _store.Replace(source.Name, items, now);

        var skippedHosts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (FeedItem item in items.OrderByDescending(item => item.Published).Take(ThumbnailsPerSource))
        {
            string? skipped = await _thumbs.EnsureAsync(item, source, CancellationToken.None);
            if (skipped is not null)
            {
                skippedHosts.Add(skipped);
            }
        }

        string note = skippedHosts.Count == 0
            ? string.Empty
            : $"Thumbnails skipped: image host not listed ({string.Join(", ", skippedHosts)}). Add it to imageHosts to show them.";
        return new FeedStatus(source.Name, now, FeedStatus.Outcome.Ok, items.Count, note);
    }

    private void Restart(FeedTempo tempo)
    {
        _loop?.Cancel();
        _loop = null;
        _tempo = tempo;
        TimeSpan? every = Interval(tempo);
        if (every is null)
        {
            return;
        }

        var loop = new CancellationTokenSource();
        _loop = loop;
        _ = LoopAsync(every.Value, loop.Token);
    }

    private async Task LoopAsync(TimeSpan every, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(every, token);
            }
            catch (TaskCanceledException)
            {
                return;
            }

            await RefreshAsync();
        }
    }

    private static TimeSpan? Interval(FeedTempo tempo)
    {
        return tempo switch
        {
            FeedTempo.Minutes15 => TimeSpan.FromMinutes(15),
            FeedTempo.Minutes30 => TimeSpan.FromMinutes(30),
            FeedTempo.Hour1 => TimeSpan.FromHours(1),
            FeedTempo.Hours3 => TimeSpan.FromHours(3),
            FeedTempo.Hours6 => TimeSpan.FromHours(6),
            _ => null,
        };
    }

    private void Report(ToolMessage? message)
    {
        if (message is not null)
        {
            Reported?.Invoke(message);
        }
    }
}
