using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AgentDeck.Core;

namespace AgentDeck;

public partial class MainWindow
{
    // Right-click must not let ListBoxItem select a background terminal.
    void KeepSelection(object sender, MouseButtonEventArgs e) => e.Handled = true;

    sealed record SessionAction(SessionTab Tab, SessionKey? Key, bool Running, Profile Source)
    {
        public static SessionAction Capture(SessionTab tab) =>
            new(tab, tab.Session?.Key, tab.Session?.IsAlive == true, tab.Profile);

        public bool Current => !Tab.Closing && !Tab.Busy && Key == Tab.Session?.Key &&
            Running == (Tab.Session?.IsAlive == true) && Source == Tab.Profile;
    }

    void SessionMenuOpened(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        if (menu.PlacementTarget is not FrameworkElement { DataContext: SessionTab tab }) return;
        var action = SessionAction.Capture(tab);
        var toggle = (MenuItem)menu.Items[0];
        var edit = (MenuItem)menu.Items[1];
        toggle.Header = action.Running ? "Stop" : "Start";
        toggle.CommandParameter = action;
        toggle.IsEnabled = edit.IsEnabled = ((MenuItem)menu.Items[2]).IsEnabled = !stopping && action.Current;
        var elevation = (MenuItem)menu.Items[3];
        elevation.CommandParameter = action;
        elevation.IsEnabled = !stopping && action.Current && !action.Running;
        elevation.IsChecked = tab.Profile.RunAsAdministrator ?? defaultRunAsAdministrator;
        foreach (MenuItem choice in edit.Items)
        {
            choice.CommandParameter = action;
            choice.IsChecked = Equals(choice.Tag, tab.Profile.CliType);
            choice.IsEnabled = !choice.IsChecked;
        }
    }

    void SessionElevationClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { CommandParameter: SessionAction action } item ||
            stopping || !action.Current || action.Running) return;
        try
        {
            if (!canSave) throw new IOException("無法安全寫入 sessions.json，請修復紀錄後再變更權限。");
            manager.SaveProfile(action.Tab, action.Source with { RunAsAdministrator = item.IsChecked }, store);
        }
        catch (Exception ex)
        {
            if (smoke) Error(ex.ToString());
            else ErrorDialog.ShowError(this, ex.Message, "無法變更工作階段權限");
        }
    }

    async void SessionActionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { CommandParameter: SessionAction action } item ||
            stopping || !action.Current) return;
        try
        {
            Profile? template = null;
            if (item.Tag is string cli)
            {
                if (!canSave) throw new IOException("無法安全寫入 sessions.json，請修復紀錄後再切換。");
                template = ProfileStore.Load().FirstOrDefault(p => p.CliType == cli)
                    ?? throw new InvalidDataException($"profiles.json 找不到 {cli} 啟動範本。");
            }
            await ApplyActionAsync(action, template, store);
        }
        catch (Exception ex)
        {
            if (smoke) Error(ex.ToString());
            else if (!stopping && !action.Tab.Closing)
                ErrorDialog.ShowError(this, ex.Message, "工作階段操作失敗");
        }
    }

    async Task ApplyActionAsync(SessionAction action, Profile? template, SessionStore destination)
    {
        if (stopping || !action.Current) return;
        var tab = action.Tab;
        if (template == null && !action.Running)
        {
            await StartAsync(tab);
            return;
        }

        Profile? target = null;
        Launch? launch = null;
        if (template != null)
        {
            if (template.CliType == action.Source.CliType) return;
            target = SessionManager.SwitchTarget(tab, template);
            launch = CommandResolver.Resolve(target.Command, target.WorkingDir, target.Args);
        }

        if (!action.Running)
        {
            manager.SaveProfile(tab, target!, destination);
            return;
        }

        var dialog = new SessionConfirmation(tab, target) { Owner = this };
        if (dialog.ShowDialog() != true || stopping || !action.Current) return;
        await StopAndSwitchAsync(tab, tab.Session!.StopAsync, target, launch, destination);
    }

    async Task StopAndSwitchAsync(SessionTab tab, Func<Task> stop, Profile? target,
        Launch? launch, SessionStore destination)
    {
        var session = tab.Session!;
        tab.Busy = true;
        try
        {
            tab.Status = "Stopping";
            await stop();
            if (stopping || tab.Closing) return;
            if (session.IsAlive) throw new InvalidOperationException("尚未確認原程序已停止。");
            hooks.Revoke(session.Key);
            notifications.Forget(session.Key);
            tab.ResetActivity();
            tab.Status = "Exited";
        }
        catch
        {
            tab.Status = "Failed";
            throw;
        }
        finally { tab.Busy = false; }

        if (target == null) return;
        manager.SaveProfile(tab, target, destination);
        await StartAsync(tab, launch);
    }
}
