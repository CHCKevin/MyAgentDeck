using AgentDeck.Core;

static class HookChecks
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
    }

    public static async Task Run()
    {
        var a = new ActivityCoordinator();
        void Signal(string kind, string? turn = "a") => a.Apply(new HookEvent(kind, turn), false);
        Signal("Start");
        Signal("Waiting");
        a.Screen("Working", false);
        Check(a.Current.State == "Waiting", "native waiting");
        Signal("Resume");
        Signal("Stop");
        Check(a.Current.State == "Completed", "background");
        a.View();
        Signal("Stop");
        Check(a.Current.State == "Idle", "duplicate");
        Signal("Waiting");
        Check(a.Current.State == "Idle", "late wait after completion");
        Signal("Start", "b");
        Signal("Failed", "b");
        a.View();
        a.Screen("Idle", true);
        Check(a.Current.State == "Failed", "sticky failure");
        Signal("Start", "c");
        Signal("Stop", "b");
        Signal("Stop", null);
        Check(a.Current.State == "Working", "stale or unbound stop");
        Signal("Interrupted", "c");
        a.Screen("Idle", true);
        Check(a.Current.State == "Interrupted", "interrupt");
        a.Screen("Submitted", true);
        a.Screen("Idle", false);
        Check(a.Current.State == "Completed" && a.Current.Estimated, "fallback");
        a.View();
        Signal("Start", "d");
        Signal("Waiting", "d");
        a.Disconnect();
        a.Screen("Idle", true);
        Check(a.Current.Estimated && a.Current.State == "Idle", "fallback after disconnect");
        using var server = new HookServer();
        var key = new SessionKey(Guid.NewGuid(), 1);
        var other = new SessionKey(Guid.NewGuid(), 1);
        var token = server.Registry.Register(key, "Codex");
        var otherToken = server.Registry.Register(other, "Claude");
        var got = new TaskCompletionSource<SessionKey>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Received += (k, _) => got.TrySetResult(k);
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
        async Task<int> Send(string auth, string json)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, server.Url);
            req.Headers.Authorization = new("Bearer", auth);
            req.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            using var res = await http.SendAsync(req);
            return (int)res.StatusCode;
        }
        var valid = """{"Kind":"Start","Event":"UserPromptSubmit"}""";
        Check(await Send("invalid", valid) == 401, "invalid");
        Check(await Send(token, "{}") == 400, "malformed");
        Check(await Send(token, """{"Kind":"Start","Event":"UserPromptSubmit","prompt":"private"}""") == 400, "unexpected fields");
        Check(await Send(token, """{"Kind":"Failed","Event":"StopFailure"}""") == 400, "wrong provider");
        Check(await Send(token, new string('a', 5000)) == 413, "oversize");
        Check(await Send(otherToken, valid) == 204 && await got.Task.WaitAsync(TimeSpan.FromSeconds(2)) == other, "wrong session");
        server.Registry.Revoke(key);
        Check(await Send(token, valid) == 401, "revoked");
        var next = key with { Generation = 2 };
        Check(await Send(server.Registry.Register(next, "Codex"), valid) == 204, "new generation");
        // Block the consumer, then verify bounded ingress and recovery without using any real CLI.
        using var gate = new ManualResetEventSlim();
        var queued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Received += (_, _) =>
        {
            queued.TrySetResult();
            gate.Wait(TimeSpan.FromSeconds(10));
        };
        try
        {
            await Send(otherToken, valid);
            await queued.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var busy = false;
            for (int i = 0; i < 130 && !busy; i++)
                busy = await Send(otherToken, valid) == 503;
            Check(busy, "backpressure limit");
        }
        finally
        {
            server.Registry.Revoke(other);
            gate.Set();
        }
        var launch = CommandResolver.Resolve("pwsh", Environment.CurrentDirectory, "-NoProfile", "-Command",
            "Write-Host ('TEST'+$env:DECK_TEST_GENERATION)");
        var output = new System.Text.StringBuilder();
        await using (var session = new TerminalSession(launch, (batch, _) =>
        {
            output.Append(batch.Data);
            return Task.CompletedTask;
        }))
        {
            for (int i = 1; i <= 2; i++)
            {
                await session.RestartAsync((k, l) => l with
                {
                    ChildEnvironment = new Dictionary<string, string>
                    { ["DECK_TEST_GENERATION"] = k.Generation.ToString() }
                });
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(8));
                Check(output.ToString().Contains("TEST" + i), "per-generation PTY environment");
            }
        }
        Check(Environment.GetEnvironmentVariable("DECK_TEST_GENERATION") == null, "host polluted");
        var input = """{"hook_event_name":"UserPromptSubmit","prompt":"PRIVATE","turn_id":"PRIVATE"}"""u8.ToArray();
        var signal = HookAdapter.Parse("Codex", input);
        Check(signal?.Kind == "Start" && signal.Turn?.Length == 64 &&
            !System.Text.Json.JsonSerializer.Serialize(signal).Contains("PRIVATE"), "sensitive data");
        Check(HookAdapter.Parse("Claude", """{"hook_event_name":"StopFailure"}"""u8.ToArray())?.Kind == "Failed", "Claude");
        Check(HookAdapter.Parse("Claude", """{"hook_event_name":"Stop","agent_id":"sub"}"""u8.ToArray()) == null, "child");
        Check(HookAdapter.Parse("Antigravity", """{"hookEventName":"PreInvocation"}"""u8.ToArray())?.Kind == "Resume", "agy");
        Check(HookAdapter.Parse("Codex", """{"hook_event_name":"Other"}"""u8.ToArray()) == null, "unknown");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await HookAdapter.ForwardAsync("Codex", "1", token, new MemoryStream(input));
        Check(watch.Elapsed < TimeSpan.FromSeconds(2), "offline timeout");
        Console.WriteLine($"PASS offline {watch.ElapsedMilliseconds}ms");
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(folder.FullName, "hooks.json");
            var config = new HookConfigManager("Codex", file, @"C:\Test Folder\AgentDeck.exe");
            File.WriteAllText(file, """{"other":1}""");
            var preview = config.Preview(true);
            Check(!File.ReadAllText(file).Contains("AgentDeck"), "no consent");
            File.WriteAllText(file, """{"other":2}""");
            try { config.Apply(preview); throw new Exception("missed conflict"); }
            catch (IOException) { }
            config.Apply(config.Preview(true));
            Check(config.Installed && File.ReadAllText(file).Contains("other"), "merge");
            config.Apply(config.Preview(false));
            Check(!config.Installed && File.ReadAllText(file).Contains("other"), "remove");
            config.Apply(config.Restore());
            Check(config.Installed, "restore");
            File.AppendAllText(file, " ");
            try { config.Restore(); throw new Exception("unsafe restore"); }
            catch (IOException) { }
            var agyFile = Path.Combine(folder.FullName, "agy.json");
            var agy = new HookConfigManager("Antigravity", agyFile, @"C:\Test Folder\AgentDeck.exe");
            agy.Apply(agy.Preview(true));
            Check(agy.Installed, "agy install");
            agy.Apply(agy.Restore());
            Check(!File.Exists(agyFile), "restore absence");
            File.WriteAllText(agyFile, "{bad json");
            try { agy.Preview(true); throw new Exception("Invalid settings accepted"); }
            catch (System.Text.Json.JsonException) { }
            Check(File.ReadAllText(agyFile) == "{bad json", "damaged file modified");
        }
        finally { folder.Delete(true); }
        Console.WriteLine("PASS hooks");
    }
}
