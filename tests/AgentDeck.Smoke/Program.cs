using AgentDeck.Core;
using System.Diagnostics;
using System.Text;

try
{
    if (args.Contains("--elevation"))
    {
        await ElevationChecks.RunAsync();
        return 0;
    }
    NotificationChecks.Run();
    GroupingChecks.Run();
    if (args.Contains("--grouping")) return 0;
    if (args.Contains("--notifications")) return 0;
    await HookChecks.Run();
    if (args.Contains("--hooks")) return 0;
    await ElevationChecks.RunAsync();
    var cwd = Environment.CurrentDirectory;
    async Task Probe(string command, string pattern, string? input, params string[] arguments)
    {
        var launch = CommandResolver.Resolve(command, cwd, arguments);
        await using var pty = await PtyProcess.StartAsync(launch);
        int pid = pty.Pid;
        var output = new StringBuilder();
        var matched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = Task.Run(async () =>
        {
            char[] buffer = new char[1024];
            try
            {
                while (await pty.Output.ReadAsync(buffer) is > 0 and var count)
                {
                    output.Append(buffer, 0, count);
                    if (System.Text.RegularExpressions.Regex.IsMatch(output.ToString(), pattern)) matched.TrySetResult();
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        });
        if (input != null)
        {
            pty.Resize(120, 35);
            await pty.WriteAsync(input);
            await matched.Task.WaitAsync(TimeSpan.FromSeconds(8));
        }
        else if (await pty.Exit.WaitAsync(TimeSpan.FromSeconds(15)) != 0)
            throw new Exception(command + " failed " + output);
        var child = System.Text.RegularExpressions.Regex.Match(output.ToString(), @"child=(\d+)");
        if (input != null && !child.Success) throw new Exception("Child PID missing");
        await pty.DisposeAsync();
        if (child.Success)
        {
            try
            {
                using var sub = Process.GetProcessById(int.Parse(child.Groups[1].Value));
                await sub.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
            }
            catch (ArgumentException) { }
        }
        await read.WaitAsync(TimeSpan.FromSeconds(4));
        if (!matched.Task.IsCompleted) throw new Exception(command + " missing marker " + output);
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!process.HasExited) throw new Exception("Orphan " + pid);
        }
        catch (ArgumentException) { }
        Console.WriteLine($"PASS {command} pid={pid}");
    }

    await Probe("pwsh", "測試42", "測試\r", "-NoLogo", "-NoProfile", "-Command",
        "$p = Start-Process pwsh -ArgumentList '-NoProfile -Command Start-Sleep 20' -NoNewWindow -PassThru; Write-Host child=$($p.Id); [Console]::WriteLine([Console]::ReadLine() + 42); Start-Sleep 20");
    if (args.Contains("--agy"))
        await Probe("agy", @"\d+\.\d+\.\d+", null, "--version");
    if (args.Contains("--cli"))
    {
        await Probe("codex", "codex", null, "--version");
        await Probe("claude", "Claude", null, "--version");
    }

    var batches = new List<OutputBatch>();
    await using (var session = new TerminalSession(CommandResolver.Resolve("pwsh", cwd,
        "-NoProfile", "-Command", "Write-Host '完成'"), (batch, _) =>
        {
            batches.Add(batch);
            return Task.CompletedTask;
        }))
    {
        for (int i = 1; i <= 2; i++)
        {
            await session.RestartAsync();
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(6));
            if (session.IsAlive || session.ExitCode != 0 || session.State != SessionState.Exited || session.Key.Generation != i ||
                !batches.Any(b => b.Key == session.Key && b.Data.Contains("完成")))
                throw new Exception("Restart failed");
        }
    }
    Console.WriteLine("PASS restart");
    var key = new SessionKey(Guid.NewGuid(), 1);
    var data = string.Concat(Enumerable.Repeat(new string('中', 4095) + "🚀", 150));
    var result = new StringBuilder();
    var ack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    int sent = 0;
    var delivery = TerminalOutputPump.RunAsync(new StringReader(data), key, async (batch, ct) =>
    {
        if (++sent != batch.Sequence || batch.Key != key) throw new Exception("Ordering");
        result.Append(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(batch.Data)));
        await ack.Task.WaitAsync(ct);
    }, default);
    await Task.Delay(250);
    if (sent != 1) throw new Exception("Missing backpressure");
    ack.SetResult();
    await delivery.WaitAsync(TimeSpan.FromSeconds(10));
    if (result.ToString() != data) throw new Exception("Corrupt output");
    Console.WriteLine("PASS backpressure + Unicode");
    static Task ClosedRead(Task exit) => TerminalOutputPump.RunAsync(
        new ClosedPipe(), new SessionKey(Guid.NewGuid(), 1), (_, _) => Task.CompletedTask, default, exit);
    await ClosedRead(Task.CompletedTask);
    try
    {
        await ClosedRead(Task.Delay(Timeout.Infinite));
        throw new Exception("Read failure hidden while process is active");
    }
    catch (IOException e) when ((e.HResult & 0xffff) == 6) { }
    Console.WriteLine("PASS EOF only after exit");
    var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var busy = new TerminalSession(CommandResolver.Resolve("pwsh", cwd, "-NoProfile", "-Command",
        "while ($true) { [Console]::WriteLine('x' * 4096) }"), (batch, ct) =>
    {
        if (batch.Key.Generation > 1)
        {
            batches.Add(batch);
            return Task.CompletedTask;
        }
        blocked.TrySetResult();
        return Task.Delay(Timeout.Infinite, ct);
    });
    try
    {
        await busy.RestartAsync();
        await blocked.Task.WaitAsync(TimeSpan.FromSeconds(6));
        await Task.Delay(300);
        var original = busy.Key;
        if (!busy.IsAlive) throw new Exception("Busy process should be alive");
        await Task.WhenAll(busy.StopAsync(), busy.StopAsync()).WaitAsync(TimeSpan.FromSeconds(6));
        if (busy.IsAlive || busy.Key != original || busy.State != SessionState.Exited || !busy.Completion.IsCompletedSuccessfully)
            throw new Exception("Blocked output did not stop cleanly");
        await busy.RestartAsync((_, _) => CommandResolver.Resolve("pwsh", cwd, "-NoProfile",
            "-Command", "Write-Host 'replacement'")).WaitAsync(TimeSpan.FromSeconds(6));
        await busy.Completion.WaitAsync(TimeSpan.FromSeconds(6));
        if (busy.Key != (original with { Generation = original.Generation + 1 }) || busy.ExitCode != 0 ||
            !batches.Any(b => b.Key == busy.Key && b.Data.Contains("replacement")))
            throw new Exception("Replacement launch failed");
    }
    finally { await busy.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(6)); }
    Console.WriteLine("PASS blocked stop + replacement launch + shutdown");
}
catch (Exception e) { Console.Error.WriteLine(e); return 1; }
return 0;

sealed class ClosedPipe : TextReader
{
    public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        => ValueTask.FromException<int>(new IOException("Invalid handle", unchecked((int)0x80070006)));
}
