namespace ZhuoBrowser.Core.Policy;

/// <summary>System memory pressure, mirroring the levels macOS reports to the Mac shell.</summary>
public enum MemoryPressureLevel
{
    Nominal = 0,
    Warning = 1,
    Critical = 2,
}

/// <summary>One tab as the residency policy needs to see it (no UI types).</summary>
public sealed record TabResidencyCandidate(string Id, bool IsHome, long LastActiveTicks);

/// <summary>Ids that keep a live renderer, ids that may be frozen, and the budget actually used.</summary>
public sealed record TabResidencyPlan(
    IReadOnlySet<string> KeepAlive,
    IReadOnlySet<string> Hibernate,
    int EffectiveBudget);

/// <summary>
/// Port of the macOS <c>MemoryBudgetPolicy</c>. The contract is part of the product, not an
/// optimisation: <b>every tab stays resident by default</b>, so switching tabs never reloads a
/// page, scroll position, form input or in-page state. Freezing is opt-in (memory-saver mode) and
/// otherwise happens only under critical system pressure, which is an emergency valve.
/// </summary>
public static class TabResidencyPolicy
{
    /// <summary>Only consulted when the opt-in memory-saver mode is on.</summary>
    public const int DefaultLiveBudget = 4;

    public const int MinLiveBudget = 1;
    public const int MaxLiveBudget = 8;
    public const int WarningBudget = 3;
    public const int CriticalBudget = 1;

    /// <summary>Clamps the preference and derates it while the machine is under pressure.</summary>
    public static int EffectiveBudget(int requested, MemoryPressureLevel pressure = MemoryPressureLevel.Nominal)
    {
        var clamped = Math.Clamp(requested, MinLiveBudget, MaxLiveBudget);
        return pressure switch
        {
            MemoryPressureLevel.Warning => Math.Min(clamped, WarningBudget),
            MemoryPressureLevel.Critical => CriticalBudget,
            _ => clamped,
        };
    }

    /// <summary>
    /// Decides which tabs keep a mounted WebView. Home tabs have no renderer, so they never
    /// consume a slot; the active tab is always kept.
    /// </summary>
    public static TabResidencyPlan Evaluate(
        IReadOnlyList<TabResidencyCandidate> tabs,
        string? activeTabId,
        int budget = DefaultLiveBudget,
        MemoryPressureLevel pressure = MemoryPressureLevel.Nominal,
        bool hibernationEnabled = false)
    {
        var keepAlive = new HashSet<string>(StringComparer.Ordinal);
        var hibernate = new HashSet<string>(StringComparer.Ordinal);

        if (tabs.Count == 0)
        {
            return new TabResidencyPlan(keepAlive, hibernate, EffectiveBudget(budget, pressure));
        }

        var webTabs = tabs.Where(tab => !tab.IsHome).ToList();
        var active = tabs.FirstOrDefault(tab => tab.Id == activeTabId) ?? tabs[0];
        keepAlive.Add(active.Id);

        // Resident mode: no page is frozen unless the machine is genuinely out of memory.
        if (!hibernationEnabled && pressure != MemoryPressureLevel.Critical)
        {
            foreach (var tab in webTabs)
            {
                keepAlive.Add(tab.Id);
            }

            return new TabResidencyPlan(keepAlive, hibernate, Math.Max(keepAlive.Count, webTabs.Count));
        }

        var effective = EffectiveBudget(hibernationEnabled ? budget : CriticalBudget, pressure);
        var activeIsLive = !active.IsHome;
        var remaining = effective - (activeIsLive ? 1 : 0);
        if (remaining > 0)
        {
            foreach (var candidate in webTabs
                         .Where(tab => !keepAlive.Contains(tab.Id))
                         .OrderByDescending(tab => tab.LastActiveTicks))
            {
                if (remaining <= 0)
                {
                    break;
                }

                keepAlive.Add(candidate.Id);
                remaining--;
            }
        }

        foreach (var tab in webTabs.Where(tab => !keepAlive.Contains(tab.Id)))
        {
            hibernate.Add(tab.Id);
        }

        return new TabResidencyPlan(keepAlive, hibernate, effective);
    }
}

/// <summary>What to do when a tab is selected again.</summary>
public enum TabRestoreStrategy
{
    /// <summary>A live WebView already exists; just show it.</summary>
    ReuseLive = 0,

    /// <summary>Rebuild the page and restore the saved scroll offset.</summary>
    RestoreScroll = 1,

    /// <summary>Rebuild, restore scroll, and flag the page as possibly stale.</summary>
    RestoreScrollMarkedStale = 2,

    /// <summary>Snapshot is too old to trust; restore, then refresh from the network.</summary>
    RestoreThenRefresh = 3,

    /// <summary>No usable snapshot; plain navigation.</summary>
    Reload = 4,
}

/// <summary>Result of the restore decision, kept pure so it is unit-testable.</summary>
public sealed record TabRestoreDecision(TabRestoreStrategy Strategy, int SnapshotAgeSeconds)
{
    public bool RestoresFromSnapshot => Strategy is TabRestoreStrategy.RestoreScroll
        or TabRestoreStrategy.RestoreScrollMarkedStale or TabRestoreStrategy.RestoreThenRefresh;

    public bool ShowsStaleBadge => Strategy is TabRestoreStrategy.RestoreScrollMarkedStale
        or TabRestoreStrategy.RestoreThenRefresh;

    public bool RefreshesAfterRestore => Strategy == TabRestoreStrategy.RestoreThenRefresh;
}

/// <summary>
/// Snapshot staleness contract ported from macOS: under 15 minutes a restore is trusted, under an
/// hour it is restored but badged as possibly stale, and beyond that the tab is refreshed after the
/// restore so the reader sees current content.
/// </summary>
public static class TabRestorePolicy
{
    public const int StaleAfterSeconds = 15 * 60;
    public const int RefreshAfterSeconds = 60 * 60;

    public static TabRestoreDecision Evaluate(
        bool hasLiveView,
        bool hasSnapshot,
        int snapshotAgeSeconds,
        bool forceReload = false)
    {
        if (forceReload)
        {
            return new TabRestoreDecision(TabRestoreStrategy.Reload, snapshotAgeSeconds);
        }

        if (hasLiveView)
        {
            return new TabRestoreDecision(TabRestoreStrategy.ReuseLive, 0);
        }

        if (!hasSnapshot)
        {
            return new TabRestoreDecision(TabRestoreStrategy.Reload, 0);
        }

        var age = Math.Max(0, snapshotAgeSeconds);
        if (age >= RefreshAfterSeconds)
        {
            return new TabRestoreDecision(TabRestoreStrategy.RestoreThenRefresh, age);
        }

        if (age >= StaleAfterSeconds)
        {
            return new TabRestoreDecision(TabRestoreStrategy.RestoreScrollMarkedStale, age);
        }

        return new TabRestoreDecision(TabRestoreStrategy.RestoreScroll, age);
    }
}
