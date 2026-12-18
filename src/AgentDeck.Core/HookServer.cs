using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace AgentDeck.Core;

public sealed class HookSessionRegistry
{
    readonly ConcurrentDictionary<string, (SessionKey Key, string Cli)> entries = new();

    public string Register(SessionKey key, string cli)
    {
        Revoke(key);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        entries[token] = (key, cli);
        return token;
    }

    public void Revoke(SessionKey key)
    {
        foreach (var item in entries)
            if (item.Value.Key == key) entries.TryRemove(item.Key, out _);
    }

    internal bool Lookup(string token, out (SessionKey Key, string Cli) entry) =>
        entries.TryGetValue(token, out entry);
    internal void Clear() => entries.Clear();
}

public sealed class HookServer : IDisposable
{
    readonly HttpListener listener = new();
    readonly Channel<(string Token, HookEvent Signal)> queue =
        Channel.CreateBounded<(string, HookEvent)>(128);
    readonly SemaphoreSlim slots = new(16);
    readonly CancellationTokenSource stop = new();
    static readonly JsonSerializerOptions Json = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public HookSessionRegistry Registry { get; } = new();
    public Uri Url { get; }
    public event Action<SessionKey, HookEvent>? Received;
    public event Action<string>? Fault;

    public HookServer()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Url = new Uri($"http://127.0.0.1:{port}/activity/");
        listener.Prefixes.Add(Url.AbsoluteUri);
        try { listener.Start(); }
        catch { listener.Close(); throw; }
        _ = Task.Run(AcceptAsync);
        _ = Task.Run(DispatchAsync);
    }

    async Task DispatchAsync()
    {
        await foreach (var (token, signal) in queue.Reader.ReadAllAsync())
        {
            if (!Registry.Lookup(token, out var entry)) continue;
            try { Received?.Invoke(entry.Key, signal); }
            catch (Exception) { Fault?.Invoke("事件分派失敗"); }
        }
    }

    async Task AcceptAsync()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var ctx = await listener.GetContextAsync();
                if (!slots.Wait(0))
                {
                    ctx.Response.StatusCode = 503;
                    ctx.Response.Close();
                    Fault?.Invoke("接收端忙碌");
                    continue;
                }
                _ = HandleAsync(ctx);
            }
        }
        catch (Exception) when (stop.IsCancellationRequested) { }
        catch (Exception) { Fault?.Invoke("接收端已離線"); }
    }

    async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            using var response = ctx.Response;
            response.ContentLength64 = 0;
            response.StatusCode = 400;
            var req = ctx.Request;
            if (req.HttpMethod != "POST" || req.Url != Url || req.Headers["Origin"] != null ||
                req.RemoteEndPoint == null || !IPAddress.IsLoopback(req.RemoteEndPoint.Address)) return;
            var auth = req.Headers["Authorization"];
            if (auth == null || !auth.StartsWith("Bearer ", StringComparison.Ordinal) ||
                !Registry.Lookup(auth[7..], out var entry))
            {
                response.StatusCode = 401;
                return;
            }
            if (req.ContentLength64 is < 1 or > 4096) { response.StatusCode = 413; return; }
            var bytes = new byte[(int)req.ContentLength64];
            await req.InputStream.ReadExactlyAsync(bytes).AsTask().WaitAsync(TimeSpan.FromSeconds(1));
            HookEvent? signal;
            try { signal = JsonSerializer.Deserialize<HookEvent>(bytes, Json); }
            catch (JsonException) { return; }
            if (signal == null || !HookAdapter.Valid(entry.Cli, signal)) return;
            if (queue.Writer.TryWrite((auth[7..], signal))) response.StatusCode = 204;
            else { response.StatusCode = 503; Fault?.Invoke("事件佇列已滿"); }
        }
        catch (Exception ex) when (ex is IOException or HttpListenerException or TimeoutException or ObjectDisposedException) { }
        finally { slots.Release(); }
    }

    public void Dispose()
    {
        stop.Cancel();
        Registry.Clear();
        listener.Close();
        queue.Writer.TryComplete();
    }
}
