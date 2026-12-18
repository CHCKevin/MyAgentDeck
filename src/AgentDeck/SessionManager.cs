using System.Collections.ObjectModel;
using AgentDeck.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentDeck;

public partial class SessionTab(Profile initialProfile) : ObservableObject
{
    [ObservableProperty] Profile profile = initialProfile;
    public TerminalSession? Session { get; set; }
    public bool Busy, Closing;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusColor))]
    string status = "未啟動";
    public string StatusColor => Status switch
    {
        "Idle" => "#82B3FF",
        "Working" => "#64E1BC",
        "Waiting" => "#FFB454",
        "Completed" => "#C5A1FF",
        "Failed" => "#FF818A",
        _ => "#A5B0C6"
    };

    public void UpdateActivity(string? activity, bool visible)
    {
        if (Busy || Closing || Session?.State != SessionState.Running) return;
        Status = activity switch
        {
            "Idle" when !visible && Status is "Working" or "Completed" => "Completed",
            "Idle" or "Working" or "Waiting" => activity,
            "Unknown" => "狀態未明",
            _ => Status
        };
    }

    public void Rename(string name)
    {
        if (!string.IsNullOrWhiteSpace(name)) Profile = Profile with { Name = name.Trim() };
    }
}

public partial class SessionManager : ObservableObject
{
    public ObservableCollection<SessionTab> Tabs { get; } = [];
    [ObservableProperty] SessionTab? active;

    public void Switch(int index)
    {
        if (index >= 0 && index < Tabs.Count) Active = Tabs[index];
    }

    public SessionTab? Find(SessionKey key) =>
        Tabs.FirstOrDefault(t => !t.Closing && t.Session?.Key == key);
}
