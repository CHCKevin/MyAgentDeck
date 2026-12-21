using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Windows.ApplicationModel.DynamicDependency;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace AgentDeck;

internal sealed class WindowsToastService : IDisposable
{
    readonly string group = "AD" + Environment.ProcessId;
    AppNotificationManager? manager;
    bool initialized, registered;
    public string Diagnostic { get; private set; } = "Toast 尚未初始化";
    public event Action<string>? Invoked;
    readonly Dictionary<string, (EventWaitHandle Handle, RegisteredWaitHandle Wait)> routes = new();
    const string Prefix = @"Local\AgentDeck.Toast.";

    public bool Start()
    {
        if (registered) return true;
        try
        {
            using var user = WindowsIdentity.GetCurrent();
            if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
            {
                Diagnostic = "系統管理員模式不支援 Toast";
                return false;
            }
            if (!initialized && !Bootstrap.TryInitialize(0x00010008, out int hr))
            {
                Diagnostic = $"缺少 Windows App Runtime 1.8 或無法啟動 (0x{hr:X8})";
                return false;
            }
            initialized = true;
            manager = AppNotificationManager.Default;
            manager.NotificationInvoked += OnInvoked;
            manager.Register();
            registered = true;
            Diagnostic = manager.Setting == AppNotificationSetting.Enabled
                ? "Toast 已註冊" : $"Windows 通知不可用：{manager.Setting}";
            return true;
        }
        catch (Exception ex)
        {
            Diagnostic = $"Toast 註冊失敗 (0x{ex.HResult:X8})";
            return false;
        }
    }

    void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        Route(args);
    }

    // COM can activate another running instance. Only the event owner can select a tab.
    static void Route(AppNotificationActivatedEventArgs args)
    {
        if (args.Arguments.TryGetValue("event", out var id)) Signal(id);
    }

    static void Signal(string id)
    {
        if (id.Length != 16 || !id.All(Uri.IsHexDigit)) return;
        try
        {
            using var handle = EventWaitHandle.OpenExisting(Prefix + id);
            handle.Set();
        }
        catch (Exception) { /* Expired or inaccessible event. */ }
    }

    public void ForwardActivation()
    {
        if (!Start()) return;
        try
        {
            var activation = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activation.Data is AppNotificationActivatedEventArgs args) Route(args);
        }
        catch (Exception) { /* Never open a window for stale activations. */ }
    }

    public async Task CleanupAsync()
    {
        if (manager == null || !registered) return;
        try
        {
            foreach (var n in await manager.GetAllAsync())
            {
                if (!n.Group.StartsWith("AD", StringComparison.Ordinal) ||
                    !int.TryParse(n.Group.AsSpan(2), out int pid) || pid <= 0) continue;
                if (pid != Environment.ProcessId)
                {
                    try { using var process = Process.GetProcessById(pid); continue; }
                    catch (ArgumentException) { }
                }
                if (!routes.ContainsKey(n.Tag)) await manager.RemoveByTagAndGroupAsync(n.Tag, n.Group);
            }
        }
        catch (Exception ex) { Diagnostic = $"無法清理舊通知 (0x{ex.HResult:X8})"; }
    }

    void Unroute(string tag)
    {
        if (!routes.Remove(tag, out var route)) return;
        route.Wait.Unregister(null);
        route.Handle.Dispose();
    }

    public bool Show(string tag, string title, string message, bool silent = false)
    {
        if (!registered || manager == null) return false;
        try
        {
            if (manager.Setting != AppNotificationSetting.Enabled)
            {
                Diagnostic = $"Windows 通知不可用：{manager.Setting}";
                return false;
            }
            var toast = new AppNotificationBuilder().AddArgument("event", tag)
                .AddText(title).AddText(message).BuildNotification();
            toast.Group = group;
            toast.Tag = tag;
            toast.SuppressDisplay = silent;
            var handle = new EventWaitHandle(false, EventResetMode.AutoReset, Prefix + tag);
            var wait = ThreadPool.RegisterWaitForSingleObject(handle, (_, _) => Invoked?.Invoke(tag),
                null, Timeout.Infinite, true);
            routes.Add(tag, (handle, wait));
            manager.Show(toast);
            Diagnostic = toast.Id == 0 ? "Windows 未接受通知" : "Windows 已接受通知";
            if (toast.Id == 0) Unroute(tag);
            return toast.Id != 0;
        }
        catch (Exception ex) { Unroute(tag); Diagnostic = $"Toast 發送失敗 (0x{ex.HResult:X8})"; return false; }
    }

    public async Task RemoveAsync(string tag)
    {
        Unroute(tag);
        if (!registered || manager == null) return;
        try { await manager.RemoveByTagAndGroupAsync(tag, group); }
        catch (Exception ex) { Diagnostic = $"無法移除 Toast (0x{ex.HResult:X8})"; }
    }

    public async Task<string> ProbeAsync()
    {
        if (!Start()) return Diagnostic;
        string tag = Guid.NewGuid().ToString("N")[..16];
        var clicked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Invoked += id => clicked.TrySetResult(id);
        if (!Show(tag, "AgentDeck", "通知通道測試", true)) return Diagnostic;
        try
        {
            bool Found(AppNotification n) => n.Group == group && n.Tag == tag;
            var before = (await manager!.GetAllAsync()).Any(Found);
            Signal(tag);
            var routed = await clicked.Task.WaitAsync(TimeSpan.FromSeconds(3)) == tag;
            await RemoveAsync(tag);
            var after = (await manager.GetAllAsync()).Any(Found);
            return $"Registered; routed={routed}; present={before}; removed={!after}";
        }
        finally { await RemoveAsync(tag); }
    }

    public void Dispose()
    {
        try
        {
            foreach (var tag in routes.Keys.ToArray()) Unroute(tag);
            if (manager != null) manager.NotificationInvoked -= OnInvoked;
            if (registered) manager!.Unregister();
        }
        catch (Exception) { }
        finally
        {
            registered = false;
            if (initialized) Bootstrap.Shutdown();
            initialized = false;
        }
    }
}
