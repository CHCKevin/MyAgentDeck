using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using static AgentDeck.Core.ElevationPipe;

namespace AgentDeck.Core;

[SupportedOSPlatform("windows")]
internal sealed class ElevatedTerminal : ITerminalProcess
{
    readonly NamedPipeServerStream pipe;
    readonly NamedPipeServerStream lifetimePipe;
    readonly Process helper;
    readonly TaskCompletionSource<int> exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly SemaphoreSlim writer = new(1);
    readonly Channel<(int Cols, int Rows)> sizes = Channel.CreateBounded<(int, int)>(
        new BoundedChannelOptions(1) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    readonly Task resizeLoop;
    readonly object shutdownLock = new();
    Task? shutdown;

    ElevatedTerminal(NamedPipeServerStream pipe, NamedPipeServerStream lifetimePipe, Process helper)
    {
        this.pipe = pipe;
        this.lifetimePipe = lifetimePipe;
        this.helper = helper;
        Output = new StreamReader(new TerminalOutput(pipe, exit), Encoding.UTF8, false);
        resizeLoop = SendResizesAsync();
    }

    public TextReader Output { get; }
    public Task<int> Exit => exit.Task;
    public bool IsElevated => true;

    internal static async Task<ElevatedTerminal> StartAsync(Launch launch, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var name = Prefix + Guid.NewGuid().ToString("N");
        var pipe = Create(name);
        NamedPipeServerStream? lifetimePipe = null;
        Process? helper = null;
        try
        {
            lifetimePipe = Create(name + LifetimeSuffix);
            var startInfo = HelperStartInfo(name);
            // ShellExecute can block while Windows waits for UAC. Keep the UI responsive.
            var launchHelper = Task.Run(() => Process.Start(startInfo) ??
                throw new InvalidOperationException("無法開啟提權程序。"));
            try { helper = await launchHelper.WaitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                _ = ReleaseLateHelperAsync(launchHelper);
                throw;
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223)
            {
                throw new InvalidOperationException("已取消 UAC，未啟動管理員 Session。", e);
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(HandshakeSeconds));
            var handshake = HandshakeAsync(pipe, lifetimePipe, helper.Id, launch, deadline.Token);
            var helperExit = helper.WaitForExitAsync(deadline.Token);
            await Task.WhenAny(handshake, helperExit).ConfigureAwait(false);
            try
            {
                if (helperExit.IsCompletedSuccessfully && !handshake.IsCompleted)
                {
                    if (helper.ExitCode == ElevatedHost.IdentityFailure)
                        throw new UnauthorizedAccessException("管理員 Session 必須使用相同的 Windows 帳戶。");
                    throw new IOException("提權程序在 Session 啟動前結束。");
                }
                await handshake.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException("等待管理員 Session 啟動逾時。");
            }
            finally
            {
                await deadline.CancelAsync().ConfigureAwait(false);
                await ObserveHandshakeEndAsync(handshake).ConfigureAwait(false);
                await ObserveHandshakeEndAsync(helperExit).ConfigureAwait(false);
            }
            return new(pipe, lifetimePipe, helper);
        }
        catch
        {
            lifetimePipe?.Dispose();
            pipe.Dispose();
            helper?.Dispose();
            throw;
        }
    }

    static async Task HandshakeAsync(NamedPipeServerStream pipe, NamedPipeServerStream lifetimePipe, int helperPid,
        Launch launch, CancellationToken ct)
    {
        await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
        VerifyPeer(pipe, helperPid);
        await lifetimePipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
        VerifyPeer(lifetimePipe, helperPid);
        await ElevationPipe.WriteAsync(pipe, Message.Launch, JsonSerializer.SerializeToUtf8Bytes(launch), ct)
            .ConfigureAwait(false);
        var ready = await ReadAsync(pipe, ct).ConfigureAwait(false);
        if (ready is not { Kind: Message.Ready, Data.Length: 0 })
            throw new IOException("提權程序無法啟動終端機。");
    }

    static async Task ObserveHandshakeEndAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception) { /* The caller reports the startup error. */ }
    }

    static async Task ReleaseLateHelperAsync(Task<Process> launchHelper)
    {
        try { using var helper = await launchHelper.ConfigureAwait(false); }
        catch (Exception) { /* A cancelled session no longer owns the shell request. */ }
    }

    static ProcessStartInfo HelperStartInfo(string name)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("無法取得 AgentDeck 的執行檔路徑。");
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory
        };
        if (string.Equals(Path.GetFileName(executable), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            var entry = Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrEmpty(entry))
                throw new InvalidOperationException("無法取得 AgentDeck 的組件路徑。");
            startInfo.ArgumentList.Add(entry);
        }
        startInfo.ArgumentList.Add(ElevatedHost.Argument);
        startInfo.ArgumentList.Add(name);
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return startInfo;
    }

    public async Task WriteAsync(string text, CancellationToken ct = default)
    {
        // Split large pastes after UTF-8 encoding. The byte stream handles split codepoints.
        var bytes = Encoding.UTF8.GetBytes(text).AsMemory();
        await writer.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            while (!bytes.IsEmpty)
            {
                var length = Math.Min(bytes.Length, MaxPayload);
                await ElevationPipe.WriteAsync(pipe, Message.Input, bytes[..length], CancellationToken.None)
                    .ConfigureAwait(false);
                bytes = bytes[length..];
            }
        }
        finally { writer.Release(); }
    }

    public void Resize(int cols, int rows)
    {
        if (cols is < 1 or > 1000 || rows is < 1 or > 1000)
            throw new ArgumentOutOfRangeException();
        sizes.Writer.TryWrite((cols, rows));
    }

    async Task SendResizesAsync()
    {
        var data = new byte[8];
        try
        {
            await foreach (var (cols, rows) in sizes.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                await writer.WaitAsync().ConfigureAwait(false);
                try
                {
                    BinaryPrimitives.WriteInt32LittleEndian(data, cols);
                    BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), rows);
                    await ElevationPipe.WriteAsync(pipe, Message.Resize, data, CancellationToken.None).ConfigureAwait(false);
                }
                finally { writer.Release(); }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            lifetimePipe.Dispose();
            pipe.Dispose();
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (shutdownLock)
        {
            if (shutdown is null || shutdown.IsFaulted) shutdown = StopAsync();
            return new(shutdown);
        }
    }

    async Task StopAsync()
    {
        sizes.Writer.TryComplete();
        lifetimePipe.Dispose();
        pipe.Dispose();
        await resizeLoop.ConfigureAwait(false);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try { await helper.WaitForExitAsync(deadline.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            throw new TimeoutException("無法確認管理員 Session 已停止。");
        }
        exit.TrySetResult(helper.ExitCode);
        helper.Dispose();
    }

    sealed class TerminalOutput(PipeStream pipe, TaskCompletionSource<int> exit) : Stream
    {
        ReadOnlyMemory<byte> data;
        bool ended;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (ended || buffer.IsEmpty) return 0;
            while (data.IsEmpty)
            {
                var frame = await ElevationPipe.ReadAsync(pipe, cancellationToken).ConfigureAwait(false);
                switch (frame)
                {
                    case { Kind: Message.Output }:
                        data = frame.Data;
                        break;
                    case { Kind: Message.Exit, Data.Length: 4 }:
                        ended = true;
                        exit.TrySetResult(BinaryPrimitives.ReadInt32LittleEndian(frame.Data));
                        return 0;
                    default:
                        throw new IOException("管理員 Session 的終端機連線已中斷。");
                }
            }
            var length = Math.Min(buffer.Length, data.Length);
            data[..length].CopyTo(buffer);
            data = data[length..];
            return length;
        }
    }
}
