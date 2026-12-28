using System.ComponentModel;
using System.Windows.Threading;
using AgentDeck.Core;

namespace AgentDeck;

internal sealed record GroupHeader(SessionGroup Group, int Count, bool Collapsed)
{
    public string Label => Group switch
    {
        SessionGroup.Attention => "需要注意",
        SessionGroup.Running => "執行中",
        SessionGroup.Completed => "已完成",
        SessionGroup.Ready => "待命",
        _ => "未啟動／已結束"
    };
    public string Arrow => Collapsed ? "▸" : "▾";
}

internal sealed class SessionListViewModel
{
    readonly SessionManager manager;
    readonly HashSet<SessionGroup> collapsed;
    readonly HashSet<SessionGroup> preferred;
    readonly Dictionary<SessionTab, SessionGroup> groups = [];
    readonly Dictionary<SessionTab, long> statusOrder = [];
    readonly Dictionary<SessionTab, (DispatcherTimer Timer, long OriginalOrder)> deferredGroups = [];
    long lastChange;
    SessionTab? selectingFromClick;
    public bool Grouped { get; private set; }
    public object[] Rows { get; private set; } = [];
    public event Action? Changed;
    public event Action? ActiveRegrouped;
    public event Action<SessionListSettings>? Save;

    public SessionListViewModel(SessionManager manager, SessionListSettings settings)
    {
        this.manager = manager;
        Grouped = settings.Grouped;
        collapsed = [.. settings.Collapsed];
        preferred = [.. settings.Collapsed];
        manager.Tabs.CollectionChanged += (_, _) => Sync();
        manager.PropertyChanged += ActiveChanged;
        Sync();
    }

    void Sync()
    {
        foreach (var tab in groups.Keys.Except(manager.Tabs).ToArray())
        {
            tab.PropertyChanged -= StatusChanged;
            StopDeferral(tab);
            tab.HasStatusChange = false;
            groups.Remove(tab);
            statusOrder.Remove(tab);
        }
        foreach (var tab in manager.Tabs)
            if (groups.TryAdd(tab, SessionGroupPolicy.Classify(tab.Status)))
                tab.PropertyChanged += StatusChanged;
        Refresh();
    }

    void StatusChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not SessionTab tab || e.PropertyName != nameof(SessionTab.Status)) return;
        if (tab.Status == "Idle" || manager.Active == tab)
            tab.HasStatusChange = false;
        else if (!Grouped)
            tab.HasStatusChange = true;

        var originalOrder = statusOrder.GetValueOrDefault(tab);
        statusOrder[tab] = ++lastChange;
        var next = SessionGroupPolicy.Classify(tab.Status);
        if (deferredGroups.ContainsKey(tab)) return;
        if (Grouped && selectingFromClick == tab && next != groups[tab])
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, _) => EndDeferral(tab);
            deferredGroups.Add(tab, (timer, originalOrder));
            timer.Start();
            return;
        }
        UpdateGroup(tab, next);
        if (Grouped) Refresh();
    }

    void UpdateGroup(SessionTab tab, SessionGroup next, bool reveal = false)
    {
        groups[tab] = next;
        if (next == SessionGroup.Attention || reveal) collapsed.Remove(next);
    }

    bool StopDeferral(SessionTab tab)
    {
        if (!deferredGroups.Remove(tab, out var deferred)) return false;
        deferred.Timer.Stop();
        return true;
    }

    void EndDeferral(SessionTab tab)
    {
        if (!StopDeferral(tab)) return;
        bool active = manager.Active == tab;
        UpdateGroup(tab, SessionGroupPolicy.Classify(tab.Status), reveal: active);
        Refresh();
        if (active) ActiveRegrouped?.Invoke();
    }

    void ActiveChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SessionManager.Active) || manager.Active is not { } tab) return;
        tab.HasStatusChange = false;
        if (selectingFromClick != tab) EndDeferral(tab);
    }

    public void SelectFromClick(SessionTab tab)
    {
        if (tab.Closing) return;
        tab.HasStatusChange = false;
        selectingFromClick = tab;
        try { manager.Active = tab; }
        finally { selectingFromClick = null; }
    }

    public void ToggleMode()
    {
        foreach (var tab in deferredGroups.Keys.ToArray())
        {
            StopDeferral(tab);
            UpdateGroup(tab, SessionGroupPolicy.Classify(tab.Status));
        }
        Grouped = !Grouped;
        CommitView();
    }

    public void Toggle(SessionGroup group)
    {
        if (collapsed.Remove(group)) preferred.Remove(group);
        else { collapsed.Add(group); preferred.Add(group); }
        CommitView();
    }

    void CommitView()
    {
        Refresh();
        Save?.Invoke(new(Grouped, preferred.Order().ToArray()));
    }

    public void Reveal(SessionTab tab)
    {
        EndDeferral(tab);
        if (Grouped && groups.TryGetValue(tab, out var group) && collapsed.Remove(group)) Refresh();
    }

    public SessionTab? Cycle(int direction)
    {
        var visible = Rows.OfType<SessionTab>().Where(t => !t.Closing).ToArray();
        if (visible.Length == 0) return null;
        int index = Array.IndexOf(visible, manager.Active);
        if (index < 0) return direction > 0 ? visible[0] : visible[^1];
        return visible[(index + visible.Length + direction) % visible.Length];
    }

    void Refresh()
    {
        if (!Grouped) Rows = [.. manager.Tabs];
        else
        {
            var rows = new List<object>();
            foreach (var group in manager.Tabs.GroupBy(t => groups[t]).OrderBy(g => g.Key))
            {
                bool hidden = collapsed.Contains(group.Key);
                rows.Add(new GroupHeader(group.Key, group.Count(), hidden));
                if (!hidden) rows.AddRange(group.OrderByDescending(tab =>
                    deferredGroups.TryGetValue(tab, out var deferred)
                        ? deferred.OriginalOrder
                        : statusOrder.GetValueOrDefault(tab)));
            }
            Rows = rows.ToArray();
        }
        Changed?.Invoke();
    }
}
