using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using AgentDeck.Core;

namespace AgentDeck;

public partial class MainWindow
{
    readonly WindowsToastService toast = new();
    readonly SettingsStore preferences = new(Path.Combine(ProfileStore.Root, "settings.json"));
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly List<Task> cleanupTasks = [];
    NotificationCoordinator notifications = null!;
    NotificationSettings options = new();
    string storageError = "";
    bool defaultRunAsAdministrator = true;
    string elevationStorageNotice = "";

    void InitializeNotifications()
    {
        if (!smoke)
        {
            try { options = preferences.Load(); }
            catch (Exception) { storageError = "無法讀取 settings.json，暫用預設值。請檢查檔案。"; }
            try { defaultRunAsAdministrator = preferences.LoadDefaultRunAsAdministrator(); }
            catch (Exception)
            {
                defaultRunAsAdministrator = false;
                elevationStorageNotice = "無法讀取啟動設定，暫以一般權限為預設。請檢查 settings.json。";
            }
        }
        notifications = new(options, () => Environment.TickCount64);
        manager.Foreground = () => smoke || (IsActive && WindowState != WindowState.Minimized);
        manager.Tabs.CollectionChanged += (_, e) =>
        {
            if (e.OldItems != null)
                foreach (SessionTab tab in e.OldItems) tab.PropertyChanged -= TabChanged;
            if (e.NewItems != null)
                foreach (SessionTab tab in e.NewItems) tab.PropertyChanged += TabChanged;
            for (int i = 0; i < manager.Tabs.Count; i++) manager.Tabs[i].Number = i + 1;
        };
        manager.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SessionManager.Active)) View(manager.Active);
        };
        Activated += (_, _) => View(manager.Active);
        StateChanged += (_, _) => View(manager.Active);
        timer.Tick += (_, _) =>
        {
            notifications.Tick();
            timer.IsEnabled = notifications.Pending;
        };
        if (smoke) return;
        toast.Invoked += tag => Dispatcher.InvokeAsync(() => Locate(tag));
        notifications.Show += (tag, title, message) => toast.Show(tag, title, message);
        notifications.Remove += tag =>
        {
            cleanupTasks.RemoveAll(t => t.IsCompleted);
            cleanupTasks.Add(toast.RemoveAsync(tag));
        };
        notifications.Flash += enabled => TaskbarFlashService.Set(this, enabled);
        if (toast.Start()) cleanupTasks.Add(toast.CleanupAsync());
    }

    string Diagnostic() => (storageError + "  " + toast.Diagnostic).Trim();

    string SaveDefaultRunAsAdministrator(bool value)
    {
        defaultRunAsAdministrator = value;
        if (smoke) return "";
        try
        {
            preferences.SaveDefaultRunAsAdministrator(value);
            return elevationStorageNotice = "已儲存。";
        }
        catch (Exception)
        {
            return elevationStorageNotice = "本次變更未儲存。請檢查 settings.json 格式及寫入權限。";
        }
    }

    string SaveNotifications(NotificationSettings value)
    {
        options = value;
        notifications.Configure(value);
        if (!smoke)
        {
            try { preferences.Save(value); storageError = "已儲存。"; }
            catch (Exception) { storageError = "本次變更未儲存。請檢查 settings.json 格式及寫入權限。"; }
        }
        return Diagnostic();
    }

    void TabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is SessionTab tab && e.PropertyName is nameof(SessionTab.DisplayStatus)
            or nameof(SessionTab.Profile) or nameof(SessionTab.Number)) ObserveStatus(tab);
    }

    void View(SessionTab? tab)
    {
        if (stopping || tab == null || !manager.IsViewing(tab)) return;
        tab.Activity.View();
        tab.RefreshActivity();
        ObserveStatus(tab);
    }

    void ObserveStatus(SessionTab tab)
    {
        if (stopping || tab.Busy || tab.Closing || tab.Session == null) return;
        string state = tab.Status.StartsWith("Exited (", StringComparison.Ordinal) ? "Exited" : tab.Status;
        bool estimated = tab.Session.State == SessionState.Running && tab.Activity.Current.State == state &&
            tab.Activity.Current.Estimated;
        notifications.Update(tab.Session.Key, state, estimated, manager.IsViewing(tab),
            $"#{tab.Number} {tab.Profile.Name} · {tab.Profile.CliType}");
        timer.IsEnabled = notifications.Pending;
    }

    void Locate(string tag)
    {
        if (stopping || notifications.Find(tag) is not { } key || manager.Find(key) is not { Busy: false } tab) return;
        Navigate(tab);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        View(tab);
        sidebar.Reveal(tab);
        HighlightActive();
    }

    async Task StopNotificationsAsync()
    {
        timer.Stop();
        notifications.Clear();
        try { await Task.WhenAll(cleanupTasks).WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (TimeoutException) { /* Retry orphan cleanup at next launch. */ }
        toast.Dispose();
    }
}
