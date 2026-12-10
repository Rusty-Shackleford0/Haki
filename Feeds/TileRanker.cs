using System;
using System.Collections.Generic;
using System.Linq;
using Haki.Contracts;

namespace Haki.Feeds;

/// <summary>
/// Picks the tiles and works out the learned weights and the push (H-01 9.3, 9.3a). Process P22. Pure: it reads
/// what it is given and keeps nothing between calls.
/// </summary>
public sealed class TileRanker
{
    public const int WhittleAt = 30;
    public const int SuperAt = 100;
    public const int MaxPerSource = 3;
    public const int ShowMeTiles = 2;
    public const int DefaultWeight = 5;
    public const double SuperFloor = 0.05;
    public const double PushBelow = 0.10;
    public static readonly TimeSpan HalfLife = TimeSpan.FromHours(24);
    public static readonly TimeSpan DismissFor = TimeSpan.FromDays(7);

    /// <summary>
    /// Ranks the items. activeSources are the sources switched on; showMe is the category the operator asked to
    /// see after a push, until the next refresh; thumbnailFor turns an item's image address into its cached
    /// address on thumbs.haki.local, or null.
    /// </summary>
    public Ranking Rank(
        HakiSettings settings,
        IReadOnlyList<FeedItem> items,
        IReadOnlyList<HistoryEntry> history,
        ISet<string> activeSources,
        TileCategory? showMe,
        Func<string?, string?> thumbnailFor,
        DateTimeOffset now)
    {
        TileCategory[] categories = Enum.GetValues<TileCategory>();
        HistoryEntry[] recent = history.Where(entry => entry.OpenedAt > now - ReadingHistory.KeepFor).ToArray();
        int opens = recent.Length;
        WeightStage stage = opens >= SuperAt ? WeightStage.Super : opens >= WhittleAt ? WeightStage.Whittling : WeightStage.Fixed;
        Dictionary<TileCategory, double> share = categories.ToDictionary(
            category => category,
            category => opens == 0 ? 0 : recent.Count(entry => entry.Category == category) / (double)opens);

        var weights = categories.ToDictionary(category => category, category => stage switch
        {
            WeightStage.Fixed => Operator(settings, category),
            WeightStage.Whittling => ((1 + (Operator(settings, category) - 1) * 4 / 9.0) + (1 + share[category] * 4)) / 2,
            _ => Math.Max(SuperFloor, share[category]),
        });

        FeedItem[] candidates = items.Where(item => activeSources.Contains(item.Source)).ToArray();
        var picked = new List<FeedItem>();
        var perSource = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int count = Math.Clamp(settings.TileCount, 2, 16);

        if (showMe is TileCategory shown)
        {
            foreach (FeedItem item in candidates.Where(item => item.Category == shown).OrderByDescending(item => item.Published))
            {
                if (picked.Count >= Math.Min(ShowMeTiles, count))
                {
                    break;
                }

                TryTake(item, picked, perSource);
            }
        }

        foreach (FeedItem item in candidates.OrderByDescending(item => weights[item.Category] * Recency(item, now)))
        {
            if (picked.Count >= count)
            {
                break;
            }

            if (!picked.Contains(item))
            {
                TryTake(item, picked, perSource);
            }
        }

        Tile[] tiles = picked
            .Select(item => new Tile(item.Id, item.Title, item.Source, item.Category, item.Link, thumbnailFor(item.ThumbnailAddress), item.Published))
            .ToArray();

        CategoryPush? push = null;
        if (stage != WeightStage.Fixed && showMe is null)
        {
            IReadOnlyDictionary<TileCategory, DateTimeOffset> dismissed = settings.PushDismissedUntil ?? new Dictionary<TileCategory, DateTimeOffset>();
            TileCategory? skipped = categories
                .Where(category => share[category] < PushBelow
                    && !(dismissed.TryGetValue(category, out DateTimeOffset until) && until > now)
                    && candidates.Any(item => item.Category == category))
                .OrderBy(category => share[category])
                .Select(category => (TileCategory?)category)
                .FirstOrDefault();
            if (skipped is TileCategory category)
            {
                push = new CategoryPush(category, $"You have not opened {category} lately. Show some?");
            }
        }

        return new Ranking(
            stage,
            categories.Select(category => new CategoryWeight(category, Math.Round(weights[category], 2))).ToArray(),
            tiles,
            push);
    }

    private static int Operator(HakiSettings settings, TileCategory category)
    {
        return settings.CategoryWeights is not null && settings.CategoryWeights.TryGetValue(category, out int weight)
            ? Math.Clamp(weight, 1, 10)
            : DefaultWeight;
    }

    /// <summary>One for a new item, halving every 24 hours of age.</summary>
    private static double Recency(FeedItem item, DateTimeOffset now)
    {
        double hours = Math.Max(0, (now - item.Published).TotalHours);
        return Math.Pow(0.5, hours / HalfLife.TotalHours);
    }

    private static void TryTake(FeedItem item, List<FeedItem> picked, Dictionary<string, int> perSource)
    {
        perSource.TryGetValue(item.Source, out int taken);
        if (taken < MaxPerSource)
        {
            picked.Add(item);
            perSource[item.Source] = taken + 1;
        }
    }

    /// <summary>What one ranking gives. Nested because only the ranker makes it.</summary>
    public sealed record Ranking(WeightStage Stage, IReadOnlyList<CategoryWeight> Weights, IReadOnlyList<Tile> Tiles, CategoryPush? Push);
}
