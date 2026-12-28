using System.ComponentModel;
using System.IO.Pipes;
using AgentDeck.Core;

static class ElevationChecks
{
    public static async Task RunAsync()
    {
        await CheckDeniedThenRetriedAsync();
        await CheckDisconnectAsync();
        if (OperatingSystem.IsWindows()) await CheckElevationPipeAsync();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static async Task CheckElevationPipeAsync()
    {
        var name = "AgentDeck-smoke-" + Guid.NewGuid().ToString("N");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var server = ElevationPipe.Create(name);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await Task.WhenAll(server.WaitForConnectionAsync(timeout.Token), client.ConnectAsync(timeout.Token));
        ElevationPipe.VerifyServerUser(Environment.ProcessId);
        foreach (var pipe in new PipeStream[] { server, client })
        {
            ElevationPipe.VerifyPeer(pipe, Environment.ProcessId);
            try
            {
                ElevationPipe.VerifyPeer(pipe, Environment.ProcessId + 4);
                throw new Exception("An unexpected elevation pipe peer was accepted");
            }
            catch (UnauthorizedAccessException) { }
        }

        var payload = "輸出🚀"u8.ToArray();
        var reading = ElevationPipe.ReadAsync(server, timeout.Token);
        await ElevationPipe.WriteAsync(client, ElevationPipe.Message.Output, payload, timeout.Token);
        var frame = await reading;
        if (frame?.Kind != ElevationPipe.Message.Output || !frame.Data.SequenceEqual(payload))
            throw new Exception("Elevation pipe did not preserve the output frame");

        reading = ElevationPipe.ReadAsync(server, timeout.Token);
        await client.WriteAsync(new byte[] { (byte)ElevationPipe.Message.Output, 2, 0, 0, 0, 1 }, timeout.Token);
        await client.DisposeAsync();
        try
        {
            await reading;
            throw new Exception("A frame truncated by disconnect was accepted");
        }
        catch (IOException) { }
        Console.WriteLine("PASS elevation pipe verifies peer process and rejects truncated frames");
    }

    static async Task CheckDeniedThenRetriedAsync()
    {
        var elevated = new TestTerminal(isElevated: true);
        var ordinary = new TestTerminal(isElevated: false);
        var requested = new List<bool>();
        var denial = new InvalidOperationException("Simulated UAC denial", new Win32Exception(1223));
        await using var session = new TerminalSession(
            new Launch("unused", [], Environment.CurrentDirectory) { RunAsAdministrator = true },
            (_, _) => Task.CompletedTask,
            (launch, _) =>
            {
                requested.Add(launch.RunAsAdministrator);
                return requested.Count switch
                {
                    1 => Task.FromException<ITerminalProcess>(denial),
                    2 => Task.FromResult<ITerminalProcess>(elevated),
                    3 => Task.FromResult<ITerminalProcess>(ordinary),
                    _ => throw new Exception("Unexpected session startup")
                };
            });

        try
        {
            await session.RestartAsync();
            throw new Exception("UAC denial did not reach the caller");
        }
        catch (InvalidOperationException error) when (error == denial) { }
        var denied = session.Key;
        if (session.State != SessionState.Failed || session.IsElevated || session.IsAlive ||
            !requested.SequenceEqual(new[] { true }))
            throw new Exception("UAC denial silently started a fallback process or left the session running");

        await session.RestartAsync();
        var first = session.Key;
        if (!session.IsElevated || first.Id != denied.Id || first.Generation != denied.Generation + 1)
            throw new Exception("Retry did not start an elevated session with a fresh generation");

        await session.RestartAsync((_, launch) => launch with { RunAsAdministrator = false });
        if (session.IsElevated || !session.IsAlive || !elevated.Disposed || !requested.SequenceEqual(new[] { true, true, false }))
            throw new Exception("Explicit normal retry did not replace the elevated process");

        await session.WriteAsync(first, "stale");
        session.Resize(first, 100, 30);
        if (ordinary.Input.Count != 0 || ordinary.Size != null)
            throw new Exception("Old session generation controlled the replacement process");
        await session.WriteAsync(session.Key, "current");
        session.Resize(session.Key, 120, 40);
        if (!ordinary.Input.SequenceEqual(new[] { "current" }) || ordinary.Size != (120, 40))
            throw new Exception("Current session generation could not control the replacement process");

        Console.WriteLine("PASS elevation refusal, retry and stale generation");
    }

    static async Task CheckDisconnectAsync()
    {
        var output = new DisconnectingOutput();
        var lost = new TestTerminal(isElevated: true, output);
        var replacement = new TestTerminal(isElevated: true);
        int attempts = 0;
        await using var session = new TerminalSession(
            new Launch("unused", [], Environment.CurrentDirectory) { RunAsAdministrator = true },
            (_, _) => Task.CompletedTask,
            (_, _) => Task.FromResult<ITerminalProcess>(++attempts == 1 ? lost : replacement));
        await session.RestartAsync();
        output.Disconnect();
        try
        {
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            throw new Exception("Disconnected terminal did not report a failure");
        }
        catch (IOException) { }
        if (session.State != SessionState.Failed || session.IsElevated || session.IsAlive || !lost.Disposed)
            throw new Exception("Disconnected terminal was not released");

        await session.RestartAsync();
        if (!session.IsElevated || session.Key.Generation != 2)
            throw new Exception("Disconnected terminal could not be retried");
        Console.WriteLine("PASS elevation disconnect cleanup");
    }

    sealed class DisconnectingOutput : TextReader
    {
        readonly TaskCompletionSource<int> disconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Disconnect() => disconnected.TrySetException(new IOException("Simulated broken output pipe"));

        public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default) =>
            new(disconnected.Task.WaitAsync(cancellationToken));
    }

    sealed class TestTerminal(bool isElevated, TextReader? output = null) : ITerminalProcess
    {
        readonly TaskCompletionSource<int> exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TextReader Output { get; } = output ?? TextReader.Null;
        public Task<int> Exit => exit.Task;
        public bool IsElevated => isElevated;
        public bool Disposed { get; private set; }
        public List<string> Input { get; } = [];
        public (int Columns, int Rows)? Size { get; private set; }

        public Task WriteAsync(string text, CancellationToken ct = default)
        {
            Input.Add(text);
            return Task.CompletedTask;
        }

        public void Resize(int cols, int rows) => Size = (cols, rows);

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            exit.TrySetResult(0);
            return ValueTask.CompletedTask;
        }
    }
}
