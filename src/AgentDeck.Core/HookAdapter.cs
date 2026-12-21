using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AgentDeck.Core;

public static class HookAdapter
{
    public static string[] Events(string cli) =>
        new[] { "UserPromptSubmit", "PermissionRequest", "PostToolUse", "Interrupt", "StopFailure", "PreInvocation", "Stop" }
            .Where(name => Kind(cli, name) != null).ToArray();

    static string? Kind(string cli, string name) => cli switch
    {
        "Claude" => ClaudeHookAdapter.Map(name),
        "Codex" => CodexHookAdapter.Map(name),
        "Antigravity" => AntigravityHookAdapter.Map(name),
        _ => null
    };

    public static bool Valid(string cli, HookEvent e) =>
        e.Event != null && e.Kind != null && Kind(cli, e.Event) == e.Kind &&
        (e.Turn == null || e.Turn.Length == 64 && e.Turn.All(char.IsAsciiHexDigit));

    public static HookEvent? Parse(string cli, ReadOnlyMemory<byte> bytes)
    {
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        string? Field(string name) => root.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (Field("agent_id") != null || Field("parent_thread_id") != null || Field("parentAgentId") != null)
            return null;
        var name = Field(cli == "Antigravity" ? "hookEventName" : "hook_event_name");
        if (name == null || Kind(cli, name) is not string kind) return null;
        if (cli == "Antigravity" && name == "Stop" && !string.IsNullOrEmpty(Field("error")))
            return new("Failed", null, "StopError");
        var raw = Field("turn_id");
        string? turn = string.IsNullOrWhiteSpace(raw) ? null :
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
        return new(kind, turn, name);
    }

    public static async Task ForwardAsync(string cli, string? port, string? token, Stream input)
    {
        if (!int.TryParse(port, out int n) || n is < 1 or > 65535 ||
            token?.Length != 64 || !token.All(char.IsAsciiHexDigit)) return;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            var data = new byte[1024 * 1024 + 1];
            int length = 0;
            while (length < data.Length)
            {
                int read = await input.ReadAsync(data.AsMemory(length), timeout.Token);
                if (read == 0) break;
                length += read;
            }
            if (length == data.Length || Parse(cli, data.AsMemory(0, length)) is not { } signal) return;
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            using var body = new StringContent(JsonSerializer.Serialize(signal), Encoding.UTF8, "application/json");
            using var response = await client.PostAsync($"http://127.0.0.1:{n}/activity/", body, timeout.Token);
        }
        catch (Exception ex) when (ex is IOException or JsonException or HttpRequestException or OperationCanceledException)
        {
            // A monitoring outage must never block or veto a CLI action.
        }
    }
}

internal static class CodexHookAdapter
{
    public static string? Map(string name) => name switch
    {
        "UserPromptSubmit" => "Start",
        "PermissionRequest" => "Waiting",
        "PostToolUse" => "Resume",
        "Interrupt" => "Interrupted",
        "Stop" => "Stop",
        _ => null
    };
}

internal static class ClaudeHookAdapter
{
    public static string? Map(string name) =>
        name == "StopFailure" ? "Failed" : CodexHookAdapter.Map(name);
}

internal static class AntigravityHookAdapter
{
    public static string? Map(string name) => name switch
    {
        "PreInvocation" => "Resume",
        "Stop" => "Stop",
        "StopError" => "Failed",
        _ => null
    };
}
