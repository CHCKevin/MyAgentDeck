using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AgentDeck.Core;

namespace AgentDeck;

public partial class MainWindow : Window
{
    readonly SessionManager manager = new();
    readonly HookSettingsViewModel hooks;
    readonly SessionStore store = new(Path.Combine(ProfileStore.Root, "sessions.json"));
    bool canSave;
    readonly TerminalBridge bridge;
    SessionKey? displayed;
    long focusEpoch;
    long? deferredFocus;
    readonly bool smoke = Environment.GetCommandLineArgs().Contains("--smoke");
    bool stopping, disposed;
    string? report;

    public MainWindow()
    {
        InitializeComponent();
        var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        VersionLabel.Text = version is null or "dev" ? "dev" : "v" + version;
        DataContext = manager;
        bridge = new(Browser, manager, Handle, Error);
        Activated += ResumeTerminalFocus;
        hooks = new(manager, Dispatcher, smoke);
        InitializeNotifications();
        InitializeSessionList();
    }

    async void LoadedWindow(object sender, RoutedEventArgs e)
    {
        try
        {
            await bridge.InitializeAsync();
            if (stopping) return;
            Empty.Text = "按 Ctrl + N 開啟第一個工作階段";
            if (!smoke)
            {
                try { ProfileStore.Load(); }
                catch (Exception ex) { ErrorDialog.ShowError(this, ex.Message, "請修正 profiles.json 後重新新增"); }
                try
                {
                    Restore(store);
                    canSave = true;
                }
                catch (Exception ex)
                {
                    ErrorDialog.ShowError(this, ex.Message, "無法讀取 sessions.json，本次不會覆寫紀錄");
                }
            }
            NewButton.IsEnabled = true;
            if (smoke)
            {
                await SmokeAsync();
                report = "PASS";
                Close();
            }
        }
        catch (Exception ex) { Error(ex.ToString()); }
    }

    void Restore(SessionStore source)
    {
        foreach (var profile in source.Load()) manager.Tabs.Add(new SessionTab(profile));
        manager.Switch(0);
    }

    void Error(string message)
    {
        if (stopping) return;
        if (smoke) { report = message; Close(); return; }
        Empty.Text = "終端機發生錯誤，請重新啟動 AgentDeck";
        ErrorDialog.ShowError(this, message, "AgentDeck");
    }

    void NewClick(object sender, RoutedEventArgs e) => Handle("new", 0);
    void RefreshDetails(object sender, System.Windows.Controls.ToolTipEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SessionTab tab } row)
            row.SetCurrentValue(ToolTipProperty, tab.Details);
    }
    void RenameClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not SessionTab tab || tab.Closing || tab.Busy) return;
        var dialog = new RenameDialog(tab.Profile.CustomName) { Owner = this };
        if (dialog.ShowDialog() == true) tab.Rename(dialog.TitleBox.Text);
    }

    async void CloseTab(object sender, RoutedEventArgs e) =>
        await RemoveAsync((SessionTab)((FrameworkElement)sender).DataContext);

    void DisplayActive()
    {
        if (manager.Active is SessionTab tab && tab.Session?.Key.Generation > 0)
            Activate(tab);
        else
        {
            focusEpoch++;
            displayed = null;
            Browser.Visibility = Visibility.Hidden;
            Empty.Text = manager.Active == null ? "按 Ctrl + N 開啟第一個工作階段"
                : "工作階段尚未啟動，請在左側按右鍵選擇 Start";
        }
    }

    void ResumeTerminalFocus(object? sender, EventArgs args)
    {
        if (deferredFocus != focusEpoch || stopping || manager.Active is not { Closing: false } tab ||
            tab.Session?.Key != displayed) return;
        deferredFocus = null;
        Activate(tab);
    }

    void Activate(SessionTab tab)
    {
        if (tab.Session == null || stopping || tab.Closing) return;
        var key = tab.Session.Key;
        View(tab);
        // Release the native child before changing the terminal inside the shared WebView.
        if (displayed != null && displayed != key && IsActive) TerminalHost.Focus();
        displayed = key;
        Browser.Visibility = Visibility.Visible;
        var ticket = ++focusEpoch;
        bool Current() => ticket == focusEpoch && !stopping && !tab.Closing &&
            manager.Active == tab && tab.Session?.Key == key;
        // Loaded runs after layout and before queued keyboard input.
        Dispatcher.InvokeAsync(() =>
        {
            if (!Current()) return;
            try
            {
                if (IsActive && Browser.IsVisible) Browser.Focus();
                else deferredFocus = ticket;
                if (Current()) bridge.Post("activate", key);
            }
            catch (Exception ex) { Error(smoke ? ex.ToString() : ex.Message); }
        }, DispatcherPriority.Loaded);
    }

    async Task<SessionTab> AddAsync(Profile p, Launch launch)
    {
        var tab = new SessionTab(p);
        manager.Tabs.Add(tab);
        manager.Active = tab;
        await StartAsync(tab, launch);
        return tab;
    }

    async Task StartAsync(SessionTab tab, Launch? launch = null)
    {
        if (tab.Busy || tab.Closing || stopping) return;
        tab.Busy = true;
        tab.Status = "Starting";
        try
        {
            var p = tab.Profile;
            launch ??= CommandResolver.Resolve(p.Command, p.WorkingDir, p.Args);
            launch = launch with { RunAsAdministrator = !smoke && (p.RunAsAdministrator ?? defaultRunAsAdministrator) };
            if (!launch.RunAsAdministrator)
            {
                using var identity = WindowsIdentity.GetCurrent();
                if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                    throw new InvalidOperationException("AgentDeck 已以系統管理員身分執行。請以一般權限重新開啟 AgentDeck，再啟動一般工作階段。");
            }
            tab.Session ??= new TerminalSession(launch, bridge.SendAsync);
            var old = tab.Session.Key;
            notifications.Forget(old);
            if (old.Generation > 0) bridge.Post("dispose", old);
            bridge.Post("create", old with { Generation = old.Generation + 1 });
            hooks.Revoke(old);
            tab.ResetActivity();
            await tab.Session.RestartAsync((key, _) => hooks.Prepare(p, key, launch));
            if (tab.Closing || stopping) return;
            if (manager.Active == tab) Activate(tab);
            tab.RefreshActivity();
            _ = ObserveAsync(tab, tab.Session.Key);
        }
        catch (Exception ex)
        {
            if (tab.Session != null) hooks.Revoke(tab.Session.Key);
            tab.Status = "Failed";
            if (smoke) throw;
            if (!tab.Closing && !stopping) ErrorDialog.ShowError(this, ex.Message, "無法啟動 " + tab.Profile.Name);
        }
        finally
        {
            tab.Busy = false;
            ObserveStatus(tab);
            if (!stopping && !tab.Closing && manager.Active == tab) Navigate(tab);
        }
    }

    async Task ObserveAsync(SessionTab tab, SessionKey key)
    {
        if (tab.Session == null) return;
        try
        {
            await tab.Session.Completion;
            if (tab.Session.Key == key && !tab.Closing)
                tab.Status = tab.Session.ExitCode is int code ? $"Exited ({code})" : "Exited";
        }
        catch (Exception ex)
        {
            if (tab.Session.Key != key || tab.Closing) return;
            tab.Status = "Failed";
            Error(smoke ? ex.ToString() : ex.Message);
        }
        finally { hooks.Revoke(key); }
    }

    async Task RemoveAsync(SessionTab tab)
    {
        if (tab.Closing || stopping) return;
        tab.Closing = true;
        if (tab.Session != null) notifications.Forget(tab.Session.Key);
        if (tab.Session != null) hooks.Revoke(tab.Session.Key);
        try
        {
            if (tab.Session != null)
            {
                // A failed stop must leave the session reusable for a retry.
                if (!tab.Busy) await tab.Session.StopAsync();
                await tab.Session.DisposeAsync();
            }
            if (stopping) return;
            if (tab.Session != null) bridge.Post("dispose", tab.Session.Key);
            int index = manager.Tabs.IndexOf(tab);
            manager.Tabs.Remove(tab);
            if (manager.Active == tab || manager.Active == null)
            {
                if (manager.Tabs.Count == 0) manager.Active = null;
                else Navigate(manager.Tabs[Math.Min(index, manager.Tabs.Count - 1)]);
            }
        }
        catch (Exception ex)
        {
            tab.Closing = false;
            tab.Status = "Failed";
            Error(smoke ? ex.ToString() : ex.Message);
        }
    }

    async void Handle(string action, int index)
    {
        if (!NewButton.IsEnabled || stopping) return;
        try
        {
            switch (action)
            {
                case "new":
                    var dialog = new NewSession(ProfileStore.Load(), defaultRunAsAdministrator) { Owner = this };
                    if (dialog.ShowDialog() == true) await AddAsync(dialog.Result, dialog.Launch);
                    break;
                case "close" when manager.Active != null: await RemoveAsync(manager.Active); break;
                case "switch" when index is >= 1 and <= 9 && index <= manager.Tabs.Count:
                    Navigate(manager.Tabs[index - 1]);
                    break;
                case "next" or "prev" when manager.Tabs.Count > 0:
                    if (sidebar.Cycle(action == "next" ? 1 : -1) is { } target) manager.Active = target;
                    break;
            }
        }
        catch (Exception ex) { ErrorDialog.ShowError(this, ex.Message, "AgentDeck"); }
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

    void HookSettingsClick(object sender, RoutedEventArgs e) =>
        SettingsDialog().ShowDialog();

    HookSettingsDialog SettingsDialog() => new(hooks, options, Diagnostic(), SaveNotifications,
        defaultRunAsAdministrator, SaveDefaultRunAsAdministrator, elevationStorageNotice) { Owner = this };

    async void ClosingWindow(object? sender, CancelEventArgs e)
    {
        if (disposed) return;
        e.Cancel = true;
        if (stopping) return;
        stopping = true;
        var cleanup = StopNotificationsAsync();
        hooks.Dispose();
        await Task.Yield();
        if (canSave)
        {
            try { store.Save(manager.Tabs); }
            catch (Exception ex) { ErrorDialog.ShowError(this, ex.Message, "無法儲存工作階段"); }
        }
        try { await Task.WhenAll(manager.Tabs.Select(t => t.Session).OfType<TerminalSession>().Select(s => s.DisposeAsync().AsTask())); }
        catch (Exception ex) { report = ex.ToString(); }
        await cleanup;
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
            var cli = name switch { "claude" => "Claude", "codex" => "Codex", _ => "Antigravity" };
            var p = new Profile(name, cli, Environment.CurrentDirectory, name, ["--version"], "#FFFFFF");
            var tab = await AddAsync(p, CommandResolver.Resolve(name, p.WorkingDir, p.Args));
            await tab.Session!.Completion.WaitAsync(TimeSpan.FromSeconds(20));
            var output = await Browser.CoreWebView2.ExecuteScriptAsync(
                "Array.from({length:8},(_,i)=>active.term.buffer.active.getLine(i)?.translateToString()).join(' ')");
            if (tab.Session.ExitCode != 0 || !System.Text.RegularExpressions.Regex.IsMatch(output, @"\d+\.\d+"))
                throw new Exception(name + " version missing: " + output);
        }
    }

    async Task CheckFocusHandoffAsync()
    {
        // The preceding modal dialog tests can leave the owner behind another window.
        if (!IsActive) base.Activate();
        // Check the last rapid selection, then switch back and forth with layout in between.
        foreach (var index in new[] { 0, 1, 0 })
        {
            manager.Switch(index);
            var key = manager.Tabs[index].Session!.Key;
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Input);
            var check = $$"""
                active === sessions.get('{{key.Id}}') && active?.generation === {{key.Generation}} &&
                document.hasFocus() && document.activeElement === active.term.textarea
                """;
            for (int attempt = 0; ; attempt++)
            {
                if (await Browser.CoreWebView2.ExecuteScriptAsync(check) == "true") break;
                if (attempt == 50)
                {
                    var info = await Browser.CoreWebView2.ExecuteScriptAsync(
                        "[sessions.size,active?.generation,document.hasFocus(),document.activeElement===active?.term.textarea]");
                    throw new Exception($"Terminal focus handoff failed at tab {index}: activeWindow={IsActive}, browser={Browser.IsKeyboardFocusWithin}, visible={Browser.IsVisible}, web={info}");
                }
                await Task.Delay(40);
            }
        }
    }

    async Task SmokeAsync()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "AgentDeck.exe");
        var product = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion;
        if (VersionLabel.Text != (product == "dev" ? "dev" : "v" + product) || !VersionLabel.IsVisible)
            throw new Exception("Sidebar version differs from executable");
        RunElevationSmokeChecks();
        CheckSessionTitles();
        var settings = SettingsDialog();
        if (settings.DefaultAdministratorBox.IsChecked != true)
            throw new Exception("Expected administrator sessions by default");
        foreach (var value in new[] { false, true })
        {
            settings.DefaultAdministratorBox.IsChecked = value;
            settings.DefaultAdministratorBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (defaultRunAsAdministrator != value)
                throw new Exception("Session elevation preference not applied");
        }
        settings.NotificationPage.IsSelected = true;
        settings.EnabledBox.IsChecked = false;
        settings.EnabledBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        if (options.Enabled || settings.OptionsPanel.IsEnabled || !options.Waiting)
            throw new Exception("Notification preferences not applied");
        settings.EnabledBox.IsChecked = true;
        settings.EnabledBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        settings.HooksPage.IsSelected = true;
        settings.Show();
        settings.UpdateLayout();
        settings.Cli.SelectedIndex = 1;
        settings.Cli.IsDropDownOpen = true;
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var choices = (System.Windows.Controls.Primitives.Popup)settings.Cli.Template.FindName("PART_Popup", settings.Cli);
        if (choices.Child is not FrameworkElement { ActualWidth: > 0 })
            throw new Exception("CLI dropdown did not render");
        settings.Cli.IsDropDownOpen = false;
        if (settings.Confirm.Template.FindName("Box", settings.Confirm) is not System.Windows.Controls.Border box ||
            box.Background.ToString() != "#FF222938")
            throw new Exception("Disabled apply button lost dark theme");
        if (settings.Confirm.IsEnabled || !settings.Scope.Text.Contains("smoke-Codex.json"))
            throw new Exception("Hook settings isolation failed");
        settings.Close();
        CheckGrouping();
        await CheckSessionStatusIndicatorsAsync();
        await CheckActivityAsync();
        await CheckFolderAsync();
        await CheckRestoreAsync();
        for (int i = 0; i < 3; i++)
        {
            var p = new Profile($"test{i}", "Shell", Environment.CurrentDirectory, "pwsh",
                ["-NoProfile", "-Command", $"Write-Host 'DECK{i}'; Write-Host ('回傳' + [Console]::ReadLine() + '-' + [Console]::WindowWidth); Start-Sleep 30"], "#FFFFFF");
            await AddAsync(p, CommandResolver.Resolve(p.Command, p.WorkingDir, p.Args));
        }
        manager.Switch(1);
        manager.Switch(2);
        manager.Switch(0);
        await CheckFocusHandoffAsync();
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
                    if (manager.Active == null || manager.Tabs.Count != 2 || manager.Tabs[0].Number != 1)
                        throw new Exception("Close or renumber failed");
                    if (Environment.GetCommandLineArgs().Contains("--cli")) await CheckCliAsync();
                    return;
                }
                if (poll == 29) throw new Exception($"Expected width {cols}, actual {lines}");
            }
        }
        throw new Exception(await Browser.CoreWebView2.ExecuteScriptAsync(
            "[...sessions.values()].map(s=>[s.generation,s===active,s.term.buffer.active.getLine(0)?.translateToString()])"));
    }

    static void CheckSessionTitles()
    {
        var p = new Profile("Codex CLI", "Codex", @"D:\working\Utility\", "codex", [], "#59DBAD");
        var tab = new SessionTab(p);
        if (tab.Title != "Utility" || new SessionTab(p with { Name = "Review" }).Title != "Review")
            throw new Exception("Legacy session naming failed");
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new SessionStore(Path.Combine(dir.FullName, "sessions.json"));
            tab.Rename("  Codex CLI  ");
            store.Save([tab]);
            tab = new SessionTab(store.Load().Single());
            if (tab.Title != "Codex CLI") throw new Exception("Explicit label lost");
            tab.Rename("   ");
            store.Save([tab]);
            tab = new SessionTab(store.Load().Single());
            if (tab.Title != "Utility" || !tab.Details.StartsWith("Codex (Utility)\n" + p.WorkingDir)
                || tab.Profile.Name.Contains("Utility")) throw new Exception("Name reset or privacy failed");
            if (new SessionTab(p with { WorkingDir = @"D:\" }).Title != "D:")
                throw new Exception("Root directory title failed");
        }
        finally { dir.Delete(true); }
    }

    void CheckGrouping()
    {
        var profile = new Profile("同名", "Shell", Environment.CurrentDirectory, "pwsh", [], "#FFFFFF");
        SessionTab[] tabs = [new(profile) { Status = "Working" }, new(profile) { Status = "Waiting" },
            new(profile) { Status = "Failed" }, new(profile) { Status = "Idle" }];
        foreach (var tab in tabs) manager.Tabs.Add(tab);
        manager.Switch(0);
        GroupMode.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        void Order(params int[] expected)
        {
            if (!List.Items.OfType<SessionTab>().Select(t => t.Number).SequenceEqual(expected))
                throw new Exception("Wrong grouping order");
        }
        Order(2, 3, 1, 4);
        var column = ((System.Windows.Controls.Grid)Content).ColumnDefinitions[0];
        var width = column.Width;
        column.Width = new GridLength(column.MinWidth);
        tabs[0].Rename("MyAgentDeck-Very-Long-Project-Name");
        List.UpdateLayout();
        var row = (System.Windows.Controls.ListBoxItem)List.ItemContainerGenerator.ContainerFromItem(tabs[0]);
        var border = (System.Windows.Controls.Border)row.Template.FindName("Row", row);
        var presenter = (System.Windows.Controls.ContentPresenter)border.Child;
        var template = (System.Windows.DataTemplate)List.FindResource(new DataTemplateKey(typeof(SessionTab)));
        var title = (System.Windows.Controls.TextBlock)template.FindName("SessionTitle", presenter);
        var status = (System.Windows.Controls.TextBlock)template.FindName("SessionStatus", presenter);
        var line = string.Concat(status.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text));
        if (title.Text != tabs[0].Title || title.ActualWidth <= 0 || line != "Shell · Working"
            || status.ActualWidth <= 0 || status.ActualHeight > 22)
            throw new Exception($"Compact session layout failed: '{title.Text}' {title.ActualWidth}, '{line}' {status.ActualWidth}x{status.ActualHeight}");
        column.Width = width;
        var header = (System.Windows.Controls.ListBoxItem)List.ItemContainerGenerator.ContainerFromIndex(0);
        var button = (System.Windows.Controls.Button)System.Windows.Media.VisualTreeHelper.GetChild(header, 0);
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Order(1, 4);
        Handle("prev", 0);
        if (manager.Active != tabs[3]) throw new Exception("Reverse cycle failed");
        Handle("next", 0);
        if (manager.Active != tabs[0]) throw new Exception("Forward cycle failed");
        Handle("switch", 3);
        Order(2, 3, 1, 4);
        if (List.SelectedItem != tabs[2]) throw new Exception("Fixed number failed");
        sidebar.Toggle(SessionGroup.Attention);
        tabs[0].Status = "Waiting";
        Order(1, 2, 3, 4);
        if (manager.Active != tabs[2] || List.SelectedItem != tabs[2])
            throw new Exception("Regrouping changed selection");
        sidebar.Toggle(SessionGroup.Attention);
        sidebar.Toggle(SessionGroup.Ready);
        Order();
        Handle("next", 0);
        if (manager.Active != tabs[2]) throw new Exception("Empty cycle changed active tab");
        sidebar.Toggle(SessionGroup.Ready);
        sidebar.Toggle(SessionGroup.Attention);
        sidebar.ToggleMode();
        Order(1, 2, 3, 4);
        CheckRenderedStatusMarker(tabs[1]);
        CheckSidebarMouseRegrouping(tabs[0]);
        manager.Active = null;
        foreach (var tab in tabs) manager.Tabs.Remove(tab);
    }

    async Task CheckActivityAsync()
    {
        var p = new Profile("Activity", "Shell", Environment.CurrentDirectory, "pwsh",
            ["-NoProfile", "-Command", "Write-Host 'Working...'; $null=[Console]::ReadLine(); Write-Host 'Confirm [y/n]'; $null=[Console]::ReadLine(); [Console]::Write('PS C:\\> '); Start-Sleep 30"], "#FFFFFF");
        var tab = await AddAsync(p, CommandResolver.Resolve(p.Command, p.WorkingDir, p.Args));
        async Task Expect(string state)
        {
            for (int i = 0; i < 100 && tab.Status != state; i++) await Task.Delay(50);
            if (tab.Status != state) throw new Exception($"Expected {state}, got {tab.Status}");
        }
        await Expect("Working");
        if (!tab.DisplayStatus.Contains('≈')) throw new Exception("Missing estimate marker");
        await Browser.CoreWebView2.ExecuteScriptAsync(@"active.term.input('\r')");
        await Expect("Waiting");
        await Browser.CoreWebView2.ExecuteScriptAsync(@"active.term.input('\r')");
        await Expect("Idle");
        manager.Foreground = () => false;
        tab.UpdateActivity("Working", manager.IsViewing(tab));
        tab.UpdateActivity("Idle", manager.IsViewing(tab));
        await Expect("Completed");
        if (!notifications.Pending) throw new Exception("Background completion was not scheduled");
        sidebar.ToggleMode();
        sidebar.Toggle(SessionGroup.Ready);
        sidebar.Toggle(SessionGroup.Completed);
        manager.Active = null;
        manager.Foreground = () => true;
        Navigate(tab);
        if (List.SelectedItem != tab) throw new Exception("Hidden completed tab not revealed after read");
        if (notifications.Pending) throw new Exception("Viewed completion still scheduled");
        await Expect("Idle");
        var environment = hooks.Register(tab.Session!.Key, "Codex");
        async Task Fire(string name)
        {
            var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "AgentDeck.exe"))
            {
                UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true,
                Arguments = "--agentdeck-hook Codex"
            };
            foreach (var (key, value) in environment) start.Environment[key] = value;
            using var adapter = System.Diagnostics.Process.Start(start)!;
            await adapter.StandardInput.WriteAsync(System.Text.Json.JsonSerializer.Serialize(new
                { hook_event_name = name, turn_id = "synthetic", prompt = "PRIVATE" }));
            adapter.StandardInput.Close();
            await adapter.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
            if (adapter.ExitCode != 0) throw new Exception("Hook handler failed");
        }
        await Fire("UserPromptSubmit");
        await Expect("Working");
        string? tag = null;
        string? content = null;
        void Capture(string id, string title, string message) { tag = id; content = title + " " + message; }
        notifications.Show += Capture;
        manager.Foreground = () => false;
        await Fire("PermissionRequest");
        await Expect("Waiting");
        notifications.Show -= Capture;
        if (tag == null || content != "#1 Activity · Shell 等待操作" || notifications.Find(tag) != tab.Session.Key)
            throw new Exception("Unexpected toast identity or content");
        manager.Foreground = () => true;
        sidebar.Toggle(SessionGroup.Attention);
        Locate(tag);
        if (List.SelectedItem != tab) throw new Exception("Notification did not expand group");
        if (notifications.Find(tag) != null) throw new Exception("Viewed notification still active");
        tab.UpdateActivity("Working", true);
        if (tab.DisplayStatus != "Waiting" || tab.Details.Contains("PRIVATE"))
            throw new Exception("Native signal priority or privacy failed");
        await Fire("PostToolUse");
        await Expect("Working");
        await Fire("Stop");
        await Expect("Idle");
        sidebar.ToggleMode();
        await RemoveAsync(tab);
    }

    async Task CheckFolderAsync()
    {
        var root = Directory.CreateTempSubdirectory("AgentDeck-");
        var dialog = new NewSession([new Profile("Test", "Shell", root.FullName, "pwsh", [], "#FFFFFF")]) { Owner = this };
        void Press(Key key) => dialog.Folder.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(dialog), Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        try
        {
            var first = root.CreateSubdirectory("working");
            var second = root.CreateSubdirectory("working 中文");
            dialog.Show();
            dialog.Folder.Focus();
            dialog.Folder.Text = "worki";
            Press(Key.Tab);
            for (int i = 0; i < 40 && dialog.Folder.Text == "worki"; i++) await Task.Delay(50);
            if (dialog.Folder.Text != first.FullName + "\\") throw new Exception("Immediate Tab failed");
            dialog.Folder.Text = Path.Combine(root.FullName, "WORKI");
            for (int i = 0; i < 40 && !dialog.FolderPopup.IsOpen; i++) await Task.Delay(50);
            if (!dialog.FolderPopup.IsOpen) throw new Exception("Missing directory suggestions");
            Press(Key.Down);
            Press(Key.Tab);
            if (dialog.Folder.Text != second.FullName + "\\" || dialog.FolderPopup.IsOpen)
                throw new Exception("Directory selection failed");
        }
        finally
        {
            dialog.Close();
            root.Delete(true);
        }
    }

    async Task CheckRestoreAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), $"AgentDeck-{Guid.NewGuid()}.json");
        var testStore = new SessionStore(file);
        try
        {
            var p = new Profile("原名", "Shell", Environment.CurrentDirectory, "pwsh",
                ["-NoProfile", "-Command", "Write-Host 'RESTORED'"], "#FFFFFF");
            testStore.Save([new SessionTab(p with { Command = "missing-cli" }), new SessionTab(p),
                new SessionTab(p) { Closing = true }]);
            Restore(testStore);
            if (manager.Tabs.Count != 2 || manager.Tabs.Any(t => t.Session != null)
                || Browser.IsVisible || manager.Tabs[1].Profile.Name != p.Name)
                throw new Exception("Restore started a process or lost a tab");

            List.UpdateLayout();
            var item = (System.Windows.Controls.ListBoxItem)List.ItemContainerGenerator.ContainerFromIndex(1);
            var row = (FrameworkElement)item.Template.FindName("Row", item);
            var menu = row.ContextMenu;
            menu.PlacementTarget = row;
            menu.IsOpen = true;
            await System.Windows.Threading.Dispatcher.Yield();
            if (menu.Items.Count != 4 || menu.Items[0] is not System.Windows.Controls.MenuItem { Header: "Start" })
                throw new Exception("Restored session menu should offer Start, Edit, Rename and elevation");
            var edit = (System.Windows.Controls.MenuItem)menu.Items[1];
            edit.IsSubmenuOpen = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (edit.Items.Count != 3 || !((System.Windows.Controls.MenuItem)edit.Items[2]).IsVisible)
                throw new Exception("CLI submenu did not render");
            edit.IsSubmenuOpen = false;
            var rename = (System.Windows.Controls.MenuItem)menu.Items[2];
            _ = Dispatcher.InvokeAsync(() =>
            {
                var dialog = OwnedWindows.OfType<RenameDialog>().Single();
                dialog.TitleBox.Text = " ";
                if (!dialog.Save.IsEnabled) { dialog.DialogResult = false; return; }
                dialog.TitleBox.Text = "  測試工作階段  ";
                dialog.DialogResult = true;
            });
            rename.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            menu.IsOpen = false;
            testStore.Save(manager.Tabs);
            var saved = testStore.Load();
            if (saved[1].Name != "測試工作階段" || saved[0].Name != p.Name || manager.Tabs[1].Session != null)
                throw new Exception("Rename changed the wrong tab or started a process");
            menu.IsOpen = true;
            await System.Windows.Threading.Dispatcher.Yield();
            var restart = (System.Windows.Controls.MenuItem)menu.Items[0];
            restart.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            menu.IsOpen = false;
            var tab = manager.Tabs[1];
            for (int i = 0; tab.Busy && i < 100; i++) await Task.Delay(50);
            if (tab.Session == null || manager.Active != manager.Tabs[0] || manager.Tabs[0].Session != null)
                throw new Exception("Background Start changed selection or targeted the wrong tab");
            await tab.Session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            if (tab.Session.ExitCode != 0 || Browser.IsVisible) throw new Exception("Restore launch failed");
            manager.Active = tab;
            await CheckSessionActionsAsync(tab, testStore);
            await RemoveAsync(tab);
            await RemoveAsync(manager.Tabs[0]);
            testStore.Save(manager.Tabs);
            if (testStore.Load().Length != 0) throw new Exception("Removed tabs persisted");
        }
        finally { File.Delete(file); }
    }
}
