using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using AgentDeck.Core;

namespace AgentDeck;

public partial class MainWindow : Window
{
    readonly SessionManager manager = new();
    readonly TerminalBridge bridge;
    readonly bool smoke = Environment.GetCommandLineArgs().Contains("--smoke");
    bool stopping, disposed;
    string? report;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = manager;
        bridge = new(Browser, manager, Handle, Error);
    }

    async void LoadedWindow(object sender, RoutedEventArgs e)
    {
        try
        {
            await bridge.InitializeAsync();
            if (stopping) return;
            if (!smoke)
            {
                try { ProfileStore.Load(); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "請修正 profiles.json 後重新新增"); }
            }
            NewButton.IsEnabled = true;
            Empty.Text = "按 Ctrl + N 開啟第一個工作階段";
            if (smoke)
            {
                await SmokeAsync();
                report = "PASS";
                Close();
            }
        }
        catch (Exception ex) { Error(ex.ToString()); }
    }

    void Error(string message)
    {
        if (stopping) return;
        if (smoke) { report = message; Close(); return; }
        Empty.Text = "終端機發生錯誤，請重新啟動 AgentDeck";
        MessageBox.Show(this, message, "AgentDeck");
    }

    void NewClick(object sender, RoutedEventArgs e) => Handle("new", 0);
    void CloseActive(object sender, RoutedEventArgs e) => Handle("close", 0);
    async void RestartClick(object sender, RoutedEventArgs e)
    {
        if (manager.Active is { } tab) await StartAsync(tab);
    }

    async void CloseTab(object sender, RoutedEventArgs e) =>
        await RemoveAsync((SessionTab)((FrameworkElement)sender).DataContext);

    void Selected(object sender, RoutedEventArgs e)
    {
        if (stopping) return;
        Browser.Visibility = List.SelectedItem == null ? Visibility.Hidden : Visibility.Visible;
        if (List.SelectedItem is SessionTab tab && tab.Session.Key.Generation > 0)
            Activate(tab);
    }

    void Activate(SessionTab tab)
    {
        bridge.Post("activate", tab.Session.Key);
        Browser.Focus();
    }

    async Task<SessionTab> AddAsync(Profile p, Launch launch)
    {
        var tab = new SessionTab(p, new TerminalSession(launch, bridge.SendAsync));
        manager.Tabs.Add(tab);
        manager.Active = tab;
        await StartAsync(tab);
        return tab;
    }

    async Task StartAsync(SessionTab tab)
    {
        if (tab.Busy || tab.Closing || stopping) return;
        tab.Busy = true;
        tab.Status = "Starting";
        var old = tab.Session.Key;
        try
        {
            if (old.Generation > 0) bridge.Post("dispose", old);
            bridge.Post("create", old with { Generation = old.Generation + 1 });
            await tab.Session.RestartAsync();
            if (tab.Closing || stopping) return;
            if (manager.Active == tab) Activate(tab);
            tab.Status = "Running";
            _ = ObserveAsync(tab, tab.Session.Key);
        }
        catch (Exception ex)
        {
            tab.Status = "Failed";
            if (!tab.Closing) Error(smoke ? ex.ToString() : ex.Message);
        }
        finally { tab.Busy = false; }
    }

    async Task ObserveAsync(SessionTab tab, SessionKey key)
    {
        try
        {
            await tab.Session.Completion;
            if (tab.Session.Key == key) tab.Status = $"Exited ({tab.Session.ExitCode})";
        }
        catch (Exception ex)
        {
            if (tab.Session.Key != key || tab.Closing) return;
            tab.Status = "Failed";
            Error(smoke ? ex.ToString() : ex.Message);
        }
    }

    async Task RemoveAsync(SessionTab tab)
    {
        if (tab.Closing || stopping) return;
        tab.Closing = true;
        try
        {
            await tab.Session.DisposeAsync();
            if (stopping) return;
            bridge.Post("dispose", tab.Session.Key);
            int index = manager.Tabs.IndexOf(tab);
            manager.Tabs.Remove(tab);
            if (manager.Active == null) manager.Switch(Math.Min(index, manager.Tabs.Count - 1));
        }
        catch (Exception ex) { Error(smoke ? ex.ToString() : ex.Message); }
    }

    async void Handle(string action, int index)
    {
        if (!NewButton.IsEnabled || stopping) return;
        try
        {
            switch (action)
            {
                case "new":
                    var dialog = new NewSession(ProfileStore.Load()) { Owner = this };
                    if (dialog.ShowDialog() == true) await AddAsync(dialog.Result, dialog.Launch);
                    break;
                case "close" when manager.Active != null: await RemoveAsync(manager.Active); break;
                case "switch" when index is >= 1 and <= 9: manager.Switch(index - 1); break;
                case "next" or "prev" when manager.Tabs.Count > 0:
                    int count = manager.Tabs.Count;
                    manager.Switch((List.SelectedIndex + count + (action == "next" ? 1 : -1)) % count);
                    break;
            }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "AgentDeck"); }
    }

    void Shortcut(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        string? action = (Keyboard.Modifiers, key) switch
        {
            (ModifierKeys.Control, Key.N) => "new",
            (ModifierKeys.Control, Key.W) => "close",
            (ModifierKeys.Control, Key.Tab) => "next",
            (ModifierKeys.Control | ModifierKeys.Shift, Key.Tab) => "prev",
            (ModifierKeys.Alt, >= Key.D1 and <= Key.D9) => "switch",
            _ => null
        };
        if (action == null) return;
        e.Handled = true;
        if (!e.IsRepeat) Handle(action, key - Key.D0);
    }

    async void ClosingWindow(object? sender, CancelEventArgs e)
    {
        if (disposed) return;
        e.Cancel = true;
        if (stopping) return;
        stopping = true;
        await Task.Yield();
        try { await Task.WhenAll(manager.Tabs.Select(t => t.Session.DisposeAsync().AsTask())); }
        catch (Exception ex) { report = ex.ToString(); }
        Browser.Dispose();
        disposed = true;
        if (smoke)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "smoke.log"), report ?? "Interrupted");
            if (report != "PASS") Environment.ExitCode = 1;
        }
        Close();
    }

    async Task CheckCliAsync()
    {
        foreach (var name in new[] { "claude", "codex", "agy" })
        {
            var p = new Profile(name, name, Environment.CurrentDirectory, name, ["--version"], "#FFFFFF");
            var tab = await AddAsync(p, CommandResolver.Resolve(name, p.WorkingDir, p.Args));
            await tab.Session.Completion.WaitAsync(TimeSpan.FromSeconds(20));
            var output = await Browser.CoreWebView2.ExecuteScriptAsync(
                "Array.from({length:8},(_,i)=>active.term.buffer.active.getLine(i)?.translateToString()).join(' ')");
            if (tab.Session.ExitCode != 0 || !System.Text.RegularExpressions.Regex.IsMatch(output, @"\d+\.\d+"))
                throw new Exception(name + " version missing: " + output);
        }
    }

    async Task SmokeAsync()
    {
        for (int i = 0; i < 3; i++)
        {
            var p = new Profile($"test{i}", "Shell", Environment.CurrentDirectory, "pwsh",
                ["-NoProfile", "-Command", $"Write-Host 'DECK{i}'; Write-Host ('回傳' + [Console]::ReadLine() + '-' + [Console]::WindowWidth); Start-Sleep 30"], "#FFFFFF");
            await AddAsync(p, CommandResolver.Resolve(p.Command, p.WorkingDir, p.Args));
        }
        manager.Switch(0);
        await StartAsync(manager.Tabs[0]);
        for (int attempt = 0; attempt < 60; attempt++)
        {
            await Task.Delay(200);
            var check = await Browser.CoreWebView2.ExecuteScriptAsync(
                "sessions.size===3 && active?.generation===2 && [0,1,2].every(i=>[...sessions.values()].some(s=>s.term.buffer.active.getLine(0)?.translateToString().includes('DECK'+i)))");
            if (check != "true") continue;
            Width = 920;
            await Task.Delay(600);
            var cols = await Browser.CoreWebView2.ExecuteScriptAsync("active.term.cols");
            await Browser.CoreWebView2.ExecuteScriptAsync(@"active.term.input('中文\r')");
            for (int poll = 0; poll < 30; poll++)
            {
                await Task.Delay(150);
                var lines = await Browser.CoreWebView2.ExecuteScriptAsync(
                    "Array.from({length:6},(_,i)=>active.term.buffer.active.getLine(i)?.translateToString()).join(' ')");
                if (System.Text.Json.JsonSerializer.Deserialize<string>(lines)?.Contains("回傳中文-" + cols) == true)
                {
                    await RemoveAsync(manager.Tabs[0]);
                    if (manager.Active == null || manager.Tabs.Count != 2) throw new Exception("Close failed");
                    if (Environment.GetCommandLineArgs().Contains("--cli")) await CheckCliAsync();
                    return;
                }
                if (poll == 29) throw new Exception($"Expected width {cols}, actual {lines}");
            }
        }
        throw new Exception(await Browser.CoreWebView2.ExecuteScriptAsync(
            "[...sessions.values()].map(s=>[s.generation,s===active,s.term.buffer.active.getLine(0)?.translateToString()])"));
    }
}
