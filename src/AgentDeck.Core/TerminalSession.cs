namespace AgentDeck.Core;

public enum SessionState { Created, Starting, Running, Stopping, Exited, Failed }

public sealed class TerminalSession
    : IAsyncDisposable
{
    readonly Launch launch;
    readonly Func<OutputBatch, CancellationToken, Task> send;
    readonly Func<Launch, CancellationToken, Task<ITerminalProcess>> start;
    readonly SemaphoreSlim gate = new(1);
    readonly CancellationTokenSource lifetime = new();
    CancellationTokenSource? output;
    ITerminalProcess? current;
    Task completion = Task.CompletedTask;
    volatile SessionState state;
    public SessionState State => state;
    public bool IsAlive => current is { Exit.IsCompletedSuccessfully: false };
    public bool IsElevated => state == SessionState.Running
        && current is { IsElevated: true, Exit.IsCompleted: false };
    public SessionKey Key { get; private set; } = new(Guid.NewGuid(), 0);
    public Task Completion => completion;
    public int? ExitCode { get; private set; }
    readonly SemaphoreSlim input = new(1);

    public TerminalSession(Launch launch, Func<OutputBatch, CancellationToken, Task> send)
        : this(launch, send, StartProcessAsync) { }

    internal TerminalSession(Launch launch, Func<OutputBatch, CancellationToken, Task> send,
        Func<Launch, CancellationToken, Task<ITerminalProcess>> start)
    {
        this.launch = launch;
        this.send = send;
        this.start = start;
    }

    static async Task<ITerminalProcess> StartProcessAsync(Launch launch, CancellationToken ct)
    {
        if (!launch.RunAsAdministrator) return await PtyProcess.StartAsync(launch, ct);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("管理員 Session 僅支援 Windows。");
        return await ElevatedTerminal.StartAsync(launch, ct);
    }

    public async Task WriteAsync(SessionKey key, string text, CancellationToken ct = default)
    {
        await input.WaitAsync(ct);
        try
        {
            var process = current;
            if (state == SessionState.Running && process != null && !process.Exit.IsCompleted && Key == key)
            {
                try { await process.WriteAsync(text, ct); }
                catch (Exception error) when (ClosedDuringIo(process, error)) { }
            }
        }
        finally { input.Release(); }
    }

    public void Resize(SessionKey key, int cols, int rows)
    {
        var process = current;
        if (state != SessionState.Running || Key != key || process == null || process.Exit.IsCompleted) return;
        try { process.Resize(cols, rows); }
        catch (Exception error) when (ClosedDuringIo(process, error)) { }
    }

    bool ClosedDuringIo(ITerminalProcess process, Exception error)
    {
        // A delayed resize or input can arrive while the last batch awaits its ACK.
        return (process.Exit.IsCompleted || state != SessionState.Running || current != process)
            && error is IOException or ObjectDisposedException or System.ComponentModel.Win32Exception;
    }

    public async Task RestartAsync(Func<SessionKey, Launch, Launch>? prepare = null)
    {
        if (!await gate.WaitAsync(0)) return;
        try
        {
            lifetime.Token.ThrowIfCancellationRequested();
            await StopCoreAsync();
            Key = Key with { Generation = Key.Generation + 1 };
            ExitCode = null;
            state = SessionState.Starting;
            var configured = prepare?.Invoke(Key, launch) ?? launch;
            current = await start(configured, lifetime.Token);
            output = new();
            state = SessionState.Running;
            completion = ObserveAsync(current, Key, output.Token);
        }
        catch
        {
            state = lifetime.IsCancellationRequested ? SessionState.Exited : SessionState.Failed;
            throw;
        }
        finally { gate.Release(); }
    }

    async Task ObserveAsync(ITerminalProcess process, SessionKey key, CancellationToken ct)
    {
        var pump = TerminalOutputPump.RunAsync(process.Output, key, send, ct, process.Exit);
        try
        {
            var first = await Task.WhenAny(process.Exit, pump);
            if (first == pump) await pump;
            ExitCode = await process.Exit;
            await process.DisposeAsync();
            await pump;
            state = SessionState.Exited;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch
        {
            state = SessionState.Failed;
            throw;
        }
        finally { await process.DisposeAsync(); }
    }

    public async Task StopAsync()
    {
        await gate.WaitAsync();
        try { await StopCoreAsync(); }
        finally { gate.Release(); }
    }

    async Task StopCoreAsync()
    {
        if (current == null) return;
        state = SessionState.Stopping;
        output!.Cancel();
        try
        {
            await current.DisposeAsync();
            // A cancelled pump may finish before ObserveAsync records the process exit.
            ExitCode = await current.Exit;
        }
        catch
        {
            state = current.Exit.IsCompletedSuccessfully ? SessionState.Exited : SessionState.Failed;
            throw;
        }
        try { await completion; }
        catch when (completion.IsFaulted) { /* Completion exposes the original error. */ }
        output.Dispose();
        current = null;
        state = SessionState.Exited;
    }

    public async ValueTask DisposeAsync()
    {
        lifetime.Cancel();
        await StopAsync();
    }
}
