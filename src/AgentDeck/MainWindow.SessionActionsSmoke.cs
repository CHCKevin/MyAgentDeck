using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AgentDeck.Core;

namespace AgentDeck;

public partial class MainWindow
{
    async Task CheckSessionActionsAsync(SessionTab tab, SessionStore temporary)
    {
        var session = tab.Session!;
        var initial = session.Key;
        var original = tab.Profile;
        Profile Template(string cli) => new(cli, cli, "unused", "pwsh",
            ["-NoProfile", "-Command", $"Write-Host 'READY-{cli}'; Start-Sleep 60"], "#112233");

        async Task ExpectOutput(string cli)
        {
            for (int i = 0; i < 100; i++)
            {
                var line = await Browser.CoreWebView2.ExecuteScriptAsync(
                    "active?.term.buffer.active.getLine(0)?.translateToString()");
                if (line.Contains("READY-" + cli)) return;
                await Task.Delay(80);
            }
            throw new Exception("CLI output missing: " + cli);
        }

        async Task ConfirmAction(Profile? template, bool accept)
        {
            var reply = Dispatcher.InvokeAsync(() =>
            {
                var dialog = OwnedWindows.OfType<SessionConfirmation>().Single();
                dialog.DialogResult = accept;
            });
            await ApplyActionAsync(SessionAction.Capture(tab), template, temporary);
            await reply.Task;
        }

        var first = Template("Claude");
        await ApplyActionAsync(SessionAction.Capture(tab), first, temporary);
        if (session.IsAlive || session.Key != initial || tab.Title != original.CustomName ||
            tab.Profile.WorkingDir != original.WorkingDir || temporary.Load()[1].CliType != "Claude")
            throw new Exception("Stopped Edit changed identity or started a process");
        await ApplyActionAsync(SessionAction.Capture(tab), null, temporary);
        await ExpectOutput("Claude");
        List.UpdateLayout();
        var item = (ListBoxItem)List.ItemContainerGenerator.ContainerFromItem(tab);
        var row = (FrameworkElement)item.Template.FindName("Row", item);
        var menu = row.ContextMenu;
        menu.PlacementTarget = row;
        menu.IsOpen = true;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var edit = (MenuItem)menu.Items[1];
        if (menu.Items[0] is not MenuItem { Header: "Stop" } ||
            edit.Items[0] is not MenuItem { IsChecked: true, IsEnabled: false } ||
            edit.Items[1] is not MenuItem { IsChecked: false, IsEnabled: true })
            throw new Exception("Incorrect running session menu");
        menu.IsOpen = false;
        var running = SessionAction.Capture(tab);
        var second = Template("Codex");
        await ConfirmAction(null, false);
        await ConfirmAction(second, false);
        try
        {
            await ApplyActionAsync(running, second with { Command = "missing-" + Guid.NewGuid() }, temporary);
            throw new Exception("Accepted missing CLI");
        }
        catch (FileNotFoundException) { }
        if (!running.Current) throw new Exception("Cancelled or invalid switch changed the running session");
        try
        {
            await StopAndSwitchAsync(tab, () => Task.FromException(new TimeoutException()), second, null, temporary);
            throw new Exception("Accepted failed stop");
        }
        catch (TimeoutException) { }
        if (!running.Current || temporary.Load()[1].CliType != "Claude")
            throw new Exception("Failed stop replaced the old session");

        await ConfirmAction(second, true);
        await ExpectOutput("Codex");
        if (session.Key.Id != initial.Id || session.Key.Generation != initial.Generation + 2 ||
            !session.IsAlive || tab.Profile.CliType != "Codex" || manager.Tabs[1] != tab)
            throw new Exception("Live switch lost session identity");
        await ConfirmAction(null, true);
        await ExpectOutput("Codex");
        if (session.IsAlive || session.State != SessionState.Exited) throw new Exception("Stop failed");

        var third = Template("Antigravity");
        try
        {
            var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "sessions.json");
            await ApplyActionAsync(SessionAction.Capture(tab), third, new SessionStore(missing));
            throw new Exception("Accepted failed save");
        }
        catch (DirectoryNotFoundException) { }
        if (tab.Profile.CliType != "Codex") throw new Exception("Failed save changed the profile");
        await ApplyActionAsync(SessionAction.Capture(tab), third, temporary);
        await ApplyActionAsync(SessionAction.Capture(tab), null, temporary);
        await ExpectOutput("Antigravity");

        // Simulate an executable disappearing after preflight but before PTY creation.
        var retry = SessionManager.SwitchTarget(tab, first);
        var missingLaunch = new Launch(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exe"), [], retry.WorkingDir);
        try
        {
            await StopAndSwitchAsync(tab, session.StopAsync, retry, missingLaunch, temporary);
            throw new Exception("Unexpected successful start");
        }
        catch (Exception) when (tab.Status == "Failed" && !session.IsAlive) { }
        if (temporary.Load()[1].CliType != "Claude" || tab.Profile != retry || tab.Busy)
            throw new Exception("Launch failure lost saved target");
        await ApplyActionAsync(SessionAction.Capture(tab), null, temporary);
        await ExpectOutput("Claude");
    }
}
