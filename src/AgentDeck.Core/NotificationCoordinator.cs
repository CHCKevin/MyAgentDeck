namespace AgentDeck.Core;

static class NotificationPolicy
{
    public static string? Message(NotificationSettings s, string state) => state switch
    {
        "Waiting" when s.Waiting => "等待操作",
        "Completed" when s.Completed => "本輪完成",
        "Failed" when s.Failed => "執行失敗",
        "Interrupted" when s.Interrupted => "本輪中斷",
        "Exited" when s.Exited => "程序結束",
        _ => null
    };
}

// One entry per state transition. Repeated snapshots can only retire channels.
sealed class NotificationRegistry : Dictionary<SessionKey, NotificationRegistry.Entry>
{
    internal sealed class Entry(string state, long due, NotificationSettings settings)
    {
        public readonly string State = state;
        public readonly long Due = due;
        public readonly string Tag = Guid.NewGuid().ToString("N")[..16];
        public string Title = "";
        public bool Toast = settings.ToastEnabled;
        public bool Flash = settings.TaskbarFlashEnabled;
        public bool Sent;
    }
}

// Called on the host dispatcher, including Tick and activation lookup.
public sealed class NotificationCoordinator(NotificationSettings initial, Func<long> milliseconds)
{
    readonly NotificationRegistry entries = new();
    NotificationSettings settings = initial;
    bool flashing;
    public event Action<string, string, string>? Show;
    public event Action<string>? Remove;
    public event Action<bool>? Flash;
    public bool Pending => entries.Values.Any(e => !e.Sent && (e.Toast || e.Flash));

    public SessionKey? Find(string tag) =>
        entries.FirstOrDefault(pair => pair.Value is { Sent: true, Toast: true } && pair.Value.Tag == tag).Key;

    public void Update(SessionKey key, string state, bool estimated, bool viewed, string title)
    {
        if (!entries.TryGetValue(key, out var entry) || entry.State != state)
        {
            if (entry != null) Restrict(entry, true);
            entries[key] = entry = new(state, milliseconds() + settings.EstimatedDelaySeconds * 1000L, settings);
        }
        entry.Title = title;
        Restrict(entry, viewed);
        Deliver(entry, estimated);
        SyncFlash();
    }

    void Restrict(NotificationRegistry.Entry e, bool cancel)
    {
        bool eligible = !cancel && settings.Enabled && NotificationPolicy.Message(settings, e.State) != null;
        if (e.Toast && (!eligible || !settings.ToastEnabled))
        {
            e.Toast = false;
            if (e.Sent) Remove?.Invoke(e.Tag);
        }
        e.Flash &= eligible && settings.TaskbarFlashEnabled;
    }

    void Deliver(NotificationRegistry.Entry e, bool estimated)
    {
        if (e.Sent || !(e.Toast || e.Flash) || (estimated && milliseconds() < e.Due)) return;
        e.Sent = true;
        if (e.Toast) Show?.Invoke(e.Tag, e.Title, NotificationPolicy.Message(settings, e.State) + (estimated ? " ≈" : ""));
    }

    public void Tick()
    {
        foreach (var entry in entries.Values) Deliver(entry, true);
        SyncFlash();
    }

    public void Configure(NotificationSettings value)
    {
        settings = value;
        foreach (var entry in entries.Values) Restrict(entry, false);
        SyncFlash();
    }

    public void Forget(SessionKey key)
    {
        if (entries.Remove(key, out var entry)) Restrict(entry, true);
        SyncFlash();
    }

    public void Clear()
    {
        foreach (var entry in entries.Values) Restrict(entry, true);
        entries.Clear();
        SyncFlash();
    }

    void SyncFlash()
    {
        var next = entries.Values.Any(e => e.Sent && e.Flash);
        if (flashing == next) return;
        flashing = next;
        Flash?.Invoke(next);
    }
}
