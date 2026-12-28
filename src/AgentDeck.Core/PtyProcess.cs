using Porta.Pty;
using System.Text;

namespace AgentDeck.Core;

public sealed class PtyProcess : ITerminalProcess
{
    readonly IPtyConnection connection;
    readonly object shutdownLock = new();
    Task? shutdown;
    public int Pid => connection.Pid;
    public Task<int> Exit { get; }
    public StreamReader Output { get; }
    TextReader ITerminalProcess.Output => Output;
    bool ITerminalProcess.IsElevated => false;

    PtyProcess(IPtyConnection pty)
    {
        connection = pty;
        Output = new(pty.ReaderStream, Encoding.UTF8, false, 4096, true);
        Exit = Task.Run(() =>
        {
            while (!pty.WaitForExit(250)) { }
            return pty.ExitCode;
        });
    }

    public static async Task<PtyProcess> StartAsync(Launch launch, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var connection = await PtyProvider.SpawnAsync(new PtyOptions
        {
            App = launch.App,
            CommandLine = launch.Args,
            Cwd = launch.Directory,
            VerbatimCommandLine = launch.Verbatim,
            Environment = launch.ChildEnvironment ?? new Dictionary<string, string>(),
            Name = "xterm-256color",
            Cols = 100,
            Rows = 30
        }, ct);
        var process = new PtyProcess(connection);
        if (ct.IsCancellationRequested)
        {
            await process.DisposeAsync();
            ct.ThrowIfCancellationRequested();
        }
        return process;
    }

    public void Resize(int cols, int rows)
    {
        if (cols is < 1 or > 1000 || rows is < 1 or > 1000)
            throw new ArgumentOutOfRangeException();
        connection.Resize(cols, rows);
    }

    public async Task WriteAsync(string text, CancellationToken ct = default)
        => await WriteBytesAsync(Encoding.UTF8.GetBytes(text), ct);

    internal async Task WriteBytesAsync(ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        await connection.WriterStream.WriteAsync(bytes, ct);
        await connection.WriterStream.FlushAsync(ct);
    }

    async Task StopAsync()
    {
        try
        {
            if (!Exit.IsCompleted)
            {
                await WriteAsync("\x03").WaitAsync(TimeSpan.FromMilliseconds(300))
                    .ConfigureAwait(false);
                await Task.WhenAny(Exit, Task.Delay(400)).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or TimeoutException or ObjectDisposedException) { }
        finally
        {
            await Task.Run(async () =>
            {
                try
                {
                    if (!Exit.IsCompleted) connection.Kill();
                    // Porta.Pty owns the Process used by WaitForExit. Keep it open until the waiter finishes.
                    await Exit.WaitAsync(TimeSpan.FromSeconds(3));
                }
                catch (System.ComponentModel.Win32Exception) when (Exit.IsCompletedSuccessfully) { }
                finally
                {
                    // A timeout leaves the waiter and the handle available for another Stop.
                    if (Exit.IsCompleted) connection.Dispose();
                }
            });
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (shutdownLock)
        {
            if (shutdown == null || (shutdown.IsFaulted && !Exit.IsFaulted))
                shutdown = StopAsync();
            return new(shutdown);
        }
    }
}
