using System.IO;
using System.Windows.Threading;
using AgentDeck.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentDeck;

public sealed partial class HookSettingsViewModel : ObservableObject, IDisposable
{
    readonly HookServer? server;
    readonly SessionManager sessions;
    readonly bool smoke;
    readonly Dictionary<SessionKey, string> registered = [];
    readonly Dictionary<SessionKey, string> last = [];
    readonly string root;
    readonly string exe = Path.Combine(AppContext.BaseDirectory, "AgentDeck.exe");
    readonly Dictionary<string, string> problems = [];
    public string[] Providers { get; } = ["Claude", "Codex", "Antigravity"];
    [ObservableProperty] string provider = "Claude";
    [ObservableProperty] string diagnostic = "";
    public string Endpoint => server?.Url.AbsoluteUri ?? "接收端無法啟動，改用畫面推估";
    string Marker(string cli) => Path.Combine(root, cli + ".disabled");

    public HookSettingsViewModel(SessionManager manager, Dispatcher ui, bool smoke)
    {
        this.smoke = smoke;
        sessions = manager;
        root = smoke ? AppContext.BaseDirectory : ProfileStore.Root;
        try { server = new HookServer(); }
        catch (Exception ex) when (ex is System.Net.HttpListenerException or System.Net.Sockets.SocketException or IOException)
        {
            return;
        }

        server.Received += (key, signal) => ui.Invoke(() =>
        {
            if (!registered.TryGetValue(key, out var cli) || manager.Find(key) is not { } tab) return;
            problems.Remove(cli);
            last[key] = $"{signal.Event} · {DateTime.Now:HH:mm:ss}";
            tab.Activity.Apply(signal, manager.IsViewing(tab));
            tab.RefreshActivity();
            if (Provider == cli) Diagnostic = $"Connected · {last[key]}\n{Endpoint}";
        });
        server.Fault += reason => ui.InvokeAsync(() =>
        {
            foreach (var (key, cli) in registered)
            {
                problems[cli] = reason;
                Disconnect(key);
            }
            Refresh();
        });
    }

    void Disconnect(SessionKey key)
    {
        if (sessions.Find(key) is not { } tab) return;
        tab.Activity.Disconnect();
        tab.RefreshActivity();
    }

    public HookConfigManager Config(string cli)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string? codex = Environment.GetEnvironmentVariable("CODEX_HOME");
        var path = cli switch
        {
            "Claude" => Path.Combine(root, "claude-session.json"),
            "Codex" => Path.Combine(string.IsNullOrWhiteSpace(codex) ? Path.Combine(home, ".codex") : codex, "hooks.json"),
            "Antigravity" => Path.Combine(home, ".gemini", "config", "hooks.json"),
            _ => throw new ArgumentException(nameof(cli))
        };
        return new(cli, smoke ? Path.Combine(root, "smoke-" + cli + ".json") : path, exe);
    }

    public void Revoke(SessionKey key)
    {
        if (registered.Remove(key, out var cli) && cli == "Claude")
        {
            try { File.Delete(TempSettings(key)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { problems[cli] = "無法移除本次設定檔"; }
        }
        last.Remove(key);
        server?.Registry.Revoke(key);
    }

    public void Enable(bool value)
    {
        Directory.CreateDirectory(root);
        if (value) File.Delete(Marker(Provider));
        else
        {
            File.WriteAllText(Marker(Provider), "");
            foreach (var key in registered.Where(p => p.Value == Provider).Select(p => p.Key).ToArray())
            {
                Disconnect(key);
                Revoke(key);
            }
        }
        problems.Remove(Provider);
        Refresh();
    }

    internal IDictionary<string, string> Register(SessionKey key, string cli)
    {
        if (server == null) throw new InvalidOperationException("接收端未啟動");
        registered[key] = cli;
        return new Dictionary<string, string>
        {
            ["AGENTDECK_CLI"] = cli,
            ["AGENTDECK_PORT"] = server.Url.Port.ToString(),
            ["AGENTDECK_TOKEN"] = server.Registry.Register(key, cli)
        };
    }

    public Launch Prepare(Profile profile, SessionKey key, Launch launch)
    {
        var cli = profile.CliType;
        if (server == null || !Providers.Contains(cli) || File.Exists(Marker(cli))) return launch;
        var expected = cli switch { "Claude" => "claude", "Codex" => "codex", _ => "agy" };
        if (!string.Equals(Path.GetFileNameWithoutExtension(profile.Command), expected, StringComparison.OrdinalIgnoreCase))
            return launch;
        try
        {
            var config = Config(cli);
            if (cli == "Claude")
            {
                if (launch.Verbatim || !Path.GetFileName(launch.App).Equals("claude.exe", StringComparison.OrdinalIgnoreCase)
                    || launch.Args.Any(a => a == "--settings" || a.StartsWith("--settings=")))
                {
                    problems[cli] = "無法安全加入 --settings，保留原參數";
                    return launch;
                }
                Directory.CreateDirectory(root);
                // A short-lived file avoids Windows command-line quoting and never holds credentials.
                string path = TempSettings(key);
                File.WriteAllText(path, config.SessionSettings());
                launch = launch with { Args = ["--settings", path, .. launch.Args] };
            }
            else if (!config.Installed) return launch;
            problems.Remove(cli);
            return launch with { ChildEnvironment = Register(key, cli) };
        }
        catch (Exception ex)
        {
            problems[cli] = ex.GetType().Name;
            Revoke(key);
            return launch;
        }
    }

    string TempSettings(SessionKey key) => Path.Combine(root, $"session-{key.Id:N}-{key.Generation}.json");

    public void Refresh()
    {
        var cli = Provider;
        var recent = last.Where(x => registered.GetValueOrDefault(x.Key) == cli)
            .Select(x => x.Value).ToArray();
        try
        {
            var command = cli switch { "Claude" => "claude", "Codex" => "codex", _ => "agy" };
            string found;
            try { CommandResolver.Resolve(command, Environment.CurrentDirectory); found = "已找到 " + command; }
            catch (FileNotFoundException) { found = "PATH 找不到 " + command; }
            var state = File.Exists(Marker(cli)) ? "Disabled · 已停用" :
                server == null ? "Fallback · 畫面推估" :
                problems.TryGetValue(cli, out var reason) ? "Error · " + reason :
                recent.Length > 0 ? "Connected · " + string.Join(" / ", recent) :
                cli == "Claude" || Config(cli).Installed ? "Configured · 等待事件，請檢查 CLI 信任設定" :
                "Pending · 未套用，使用畫面推估";
            Diagnostic = $"{found}    {state}\n{Endpoint}";
        }
        catch (Exception ex) { Diagnostic = "Error · " + ex.GetType().Name; }
    }

    public void Dispose()
    {
        foreach (var key in registered.Keys.ToArray()) Revoke(key);
        server?.Dispose();
    }
}
