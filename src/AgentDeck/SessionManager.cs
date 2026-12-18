using System.Collections.ObjectModel;
using AgentDeck.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentDeck;

public partial class SessionTab(Profile profile, TerminalSession session) : ObservableObject
{
    public Profile Profile { get; } = profile;
    public TerminalSession Session { get; } = session;
    public bool Busy, Closing;
    [ObservableProperty] string status = "Starting";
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
        Tabs.FirstOrDefault(t => !t.Closing && t.Session.Key == key);
}
