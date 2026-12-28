using System.Collections.ObjectModel;
using AgentDeck.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentDeck;

public partial class SessionTab(Profile initialProfile) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title), nameof(Details))]
    Profile profile = initialProfile;
    public string Title => Profile.CustomName.Length == 0 ? Profile.DirectoryLabel : Profile.CustomName;
    [ObservableProperty] int number;
    [ObservableProperty] bool hasStatusChange;
    public TerminalSession? Session { get; set; }
    public bool IsElevated => Session is { IsAlive: true, IsElevated: true };
    public bool Busy, Closing;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusColor), nameof(DisplayStatus), nameof(Details), nameof(IsElevated))]
    string status = "未啟動";
    public string StatusColor => Status switch
    {
        "Idle" => "#82B3FF",
        "Working" => "#64E1BC",
        "Waiting" => "#FFB454",
        "Completed" => "#C5A1FF",
        "Failed" => "#FF818A",
        "Interrupted" => "#FFDE74",
        _ => "#A5B0C6"
    };

    public ActivityCoordinator Activity { get; private set; } = new();
    public string DisplayStatus => Status == Activity.Current.State && Activity.Current.Estimated ? Status + " ≈" : Status;
    public string Details
    {
        get
        {
            var s = Activity.Current;
            var heading = $"{Profile.CliType} ({Title})\n{Profile.WorkingDir}\n";
            if (Status != s.State && !(Status == "狀態未明" && s.State == "Unknown")) return heading + Status;
            var timing = s.Started is { } start
                ? $"\n開始 {start:HH:mm:ss}　經過 {((s.Ended ?? DateTimeOffset.Now) - start):g}" : "";
            var source = s.Estimated ? "終端機推估" : s.State == "Unknown" ? "" : Profile.CliType + " Hook";
            return $"{heading}{DisplayStatus}　{source}\n{s.Source} · {s.Updated:HH:mm:ss}{timing}";
        }
    }

    public void ResetActivity() => Activity = new();

    public void RefreshActivity()
    {
        if (Closing || Session?.State != SessionState.Running) return;
        Status = Activity.Current.State == "Unknown" ? "狀態未明" : Activity.Current.State;
        OnPropertyChanged(nameof(DisplayStatus));
        OnPropertyChanged(nameof(Details));
        OnPropertyChanged(nameof(IsElevated));
    }

    public void UpdateActivity(string? activity, bool visible)
    {
        if (Busy || Closing || Session?.State != SessionState.Running) return;
        Activity.Screen(activity ?? "Unknown", visible);
        RefreshActivity();
    }

    public void Rename(string name) => Profile = Profile.WithLabel(name);
}

public partial class SessionManager : ObservableObject
{
    public ObservableCollection<SessionTab> Tabs { get; } = [];
    [ObservableProperty] SessionTab? active;
    public Func<bool> Foreground { get; set; } = () => false;
    public bool IsViewing(SessionTab tab) => Active == tab && Foreground();

    public static Profile SwitchTarget(SessionTab tab, Profile template) =>
        (template with { WorkingDir = tab.Profile.WorkingDir, RunAsAdministrator = tab.Profile.RunAsAdministrator })
        .WithLabel(tab.Profile.CustomName);

    internal void SaveProfile(SessionTab tab, Profile target, SessionStore store)
    {
        store.SaveProfiles(Tabs.Where(t => !t.Closing).Select(t => t == tab ? target : t.Profile));
        tab.Profile = target;
    }

    public void Switch(int index)
    {
        if (index >= 0 && index < Tabs.Count) Active = Tabs[index];
    }

    public SessionTab? Find(SessionKey key) =>
        Tabs.FirstOrDefault(t => !t.Closing && t.Session?.Key == key);
}
