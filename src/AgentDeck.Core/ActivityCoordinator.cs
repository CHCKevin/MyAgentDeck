namespace AgentDeck.Core;

public record HookEvent(string Kind, string? Turn = null, string? Event = null);
public record ActivitySnapshot(string State, bool Estimated, string Source, DateTimeOffset Updated,
    DateTimeOffset? Started, DateTimeOffset? Ended, string? TurnId)
{
    public bool IsUnread => State == "Completed";
}

// One instance per SessionKey. Calls are serialized by the host dispatcher.
public sealed class ActivityCoordinator
{
    readonly HashSet<string> seen = [];
    string? turn;
    bool nativeWait, answered;
    int localTurn;
    public ActivitySnapshot Current { get; private set; } =
        new("Unknown", false, "尚未收到事件", DateTimeOffset.Now, null, null, null);

    bool Active => Current.State is "Working" or "Waiting";

    void Set(string state, bool estimated, string source, bool start = false, bool end = false)
    {
        var now = DateTimeOffset.Now;
        Current = new(state, estimated, source, now, start ? now : Current.Started,
            end ? now : null, turn ?? (start ? $"local-{++localTurn}" : Current.TurnId));
        nativeWait = state == "Waiting" && !estimated;
        answered = false;
    }

    public void View()
    {
        if (Current.IsUnread) Current = Current with { State = "Idle" };
    }

    public void Disconnect()
    {
        turn = null;
        if (Active) Set("Unknown", false, "監控已停用");
    }

    public void Apply(HookEvent e, bool visible)
    {
        var source = e.Event ?? e.Kind;
        if (e.Kind == "Start")
        {
            if (e.Turn != null && !seen.Add(e.Turn)) return;
            if (nativeWait && e.Turn == null && !answered) return;
            turn = e.Turn;
            Set("Working", false, source, start: true);
            return;
        }
        if (e.Turn != null && e.Turn != turn) return;
        if (turn != null && e.Turn == null) return;
        if (e.Turn != null && Current.Ended != null) return;
        if (!Active && Current.State is "Failed" or "Interrupted" or "Completed") return;
        switch (e.Kind)
        {
            case "Waiting":
                Set("Waiting", false, source, start: !Active);
                break;
            case "Resume" when Active || e.Event == "PreInvocation":
                Set("Working", false, source, start: !Active);
                break;
            case "Stop" when Active && turn != null && e.Turn == turn:
                Set(visible ? "Idle" : "Completed", false, source, end: true);
                break;
            case "Stop" when Active && turn == null && !nativeWait:
                // Without a turn identifier only the next prompt can support an estimate.
                Set("Unknown", false, source);
                break;
            case "Failed" or "Interrupted" when Active && turn == e.Turn:
                Set(e.Kind, false, source, end: true);
                break;
        }
    }

    public void Screen(string state, bool visible)
    {
        if (state == "Submitted")
        {
            if (nativeWait) { answered = true; return; }
            if (Active && !Current.Estimated) return;
            if (Current.State != "Waiting") turn = null;
            Set("Working", true, "送出輸入", start: !Active);
            return;
        }
        if (Current.State is "Failed" or "Interrupted" or "Completed" || nativeWait && !answered) return;
        if (state == "Unknown" && (Active || Current.Ended != null)) return;
        if (state == "Idle" && (Active || Current is { State: "Unknown", Source: "Stop" }))
        {
            // A registered native turn must end through its own event.
            if (turn != null && !Current.Estimated) return;
            Set(visible ? "Idle" : "Completed", true, "畫面推估", end: true);
        }
        else if (state is "Working" or "Waiting" or "Unknown" or "Idle" && Current.State != state)
            Set(state, true, "畫面推估", start: !Active && state == "Working");
    }
}
