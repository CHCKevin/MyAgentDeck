using System.IO;
using System.Text.Json;
using AgentDeck.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace AgentDeck;

sealed class TerminalBridge(WebView2 browser, SessionManager manager, Action<string, int> shortcut, Action<string> fail)
{
    const string Origin = "https://app.local/index.html";
    readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Dictionary<(SessionKey, long), TaskCompletionSource> pending = [];
    CoreWebView2 Web => browser.CoreWebView2;

    public async Task InitializeAsync()
    {
        var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(ProfileStore.Root, "WebView2"));
        await browser.EnsureCoreWebView2Async(env);
        Web.Settings.AreBrowserAcceleratorKeysEnabled = false;
        Web.Settings.AreDefaultContextMenusEnabled = false;
        Web.Settings.AreDevToolsEnabled = false;
        Web.Settings.IsZoomControlEnabled = false;
        Web.SetVirtualHostNameToFolderMapping("app.local", Path.Combine(AppContext.BaseDirectory, "Assets", "terminal"),
            CoreWebView2HostResourceAccessKind.DenyCors);
        Web.NavigationStarting += (_, e) => e.Cancel = e.Uri != Origin || ready.Task.IsCompleted;
        Web.FrameNavigationStarting += (_, e) => e.Cancel = true;
        Web.NewWindowRequested += (_, e) => e.Handled = true;
        Web.ProcessFailed += (_, e) => browser.Dispatcher.InvokeAsync(() => fail(e.ProcessFailedKind.ToString()));
        Web.WebMessageReceived += (_, e) =>
        {
            if (e.Source != Origin) return;
            var json = e.WebMessageAsJson;
            browser.Dispatcher.InvokeAsync(() => Receive(json));
        };
        Web.Navigate(Origin);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    public void Post(string type, SessionKey key, long sequence = 0, string? data = null) =>
        Web.PostWebMessageAsJson(JsonSerializer.Serialize(new { type, id = key.Id, generation = key.Generation, sequence, data }));

    public async Task SendAsync(OutputBatch batch, CancellationToken ct)
    {
        await browser.Dispatcher.InvokeAsync(async () =>
        {
            ct.ThrowIfCancellationRequested();
            var ack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var token = (batch.Key, batch.Sequence);
            pending.Add(token, ack);
            try
            {
                Post("output", batch.Key, batch.Sequence, batch.Data);
                await ack.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            }
            finally { pending.Remove(token); }
        }).Task.Unwrap();
    }

    record Message(string Type, Guid Id, int Generation, string? Data, long Sequence,
        int Cols, int Rows, string? Action, int Index);
    static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    async void Receive(string json)
    {
        try
        {
            var m = JsonSerializer.Deserialize<Message>(json, Options);
            if (m == null) return;
            if (m.Type == "ready") { ready.TrySetResult(); return; }
            var key = new SessionKey(m.Id, m.Generation);
            var tab = manager.Find(key);
            if (tab?.Session == null) return;
            if (m.Type == "ack")
            {
                if (pending.TryGetValue((key, m.Sequence), out var ack)) ack.TrySetResult();
                return;
            }
            if (m.Type == "activity")
            {
                tab.UpdateActivity(m.Data, manager.IsViewing(tab));
                return;
            }
            if (tab != manager.Active) return;
            switch (m.Type)
            {
                case "resize" when m.Cols is > 0 and <= 1000 && m.Rows is > 0 and <= 1000:
                    tab.Session.Resize(key, m.Cols, m.Rows);
                    break;
                case "input" when m.Data != null:
                    await tab.Session.WriteAsync(key, m.Data);
                    break;
                case "shortcut" when m.Action != null:
                    shortcut(m.Action, m.Index);
                    break;
            }
        }
        catch (JsonException) { }
        catch (Exception ex) { fail(ex.ToString()); }
    }
}
