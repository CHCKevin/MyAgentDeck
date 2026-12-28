using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using static AgentDeck.Core.ElevationPipe;

namespace AgentDeck.Core;

[SupportedOSPlatform("windows")]
public static class ElevatedHost
{
    public const string Argument = "--agentdeck-elevated";
    internal const int IdentityFailure = 124;
    const int HostFailure = 125;

    public static async Task<int> RunAsync(string[] args)
    {
        if (args is not [Argument, var name, var parent] ||
            !name.StartsWith(Prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(name.AsSpan(Prefix.Length), "N", out _) ||
            !int.TryParse(parent, NumberStyles.None, CultureInfo.InvariantCulture, out var parentPid) ||
            parentPid <= 0 || parentPid == Environment.ProcessId)
            return IdentityFailure;

        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification, HandleInheritability.None);
        using var lifetimePipe = new NamedPipeClientStream(".", name + LifetimeSuffix, PipeDirection.In,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(HandshakeSeconds));
        using var watch = new CancellationTokenSource();
        using var disconnected = new CancellationTokenSource();
        Task? disconnectWatch = null;
        try
        {
            using var current = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(current).IsInRole(WindowsBuiltInRole.Administrator))
                return IdentityFailure;
            VerifyServerUser(parentPid);
            await pipe.ConnectAsync(deadline.Token).ConfigureAwait(false);
            VerifyPeer(pipe, parentPid);
            await lifetimePipe.ConnectAsync(deadline.Token).ConfigureAwait(false);
            VerifyPeer(lifetimePipe, parentPid);
        }
        catch (Exception)
        {
            // Another account cannot access this pipe. Do not read any launch data.
            return IdentityFailure;
        }

        try
        {
            var launchFrame = await ReadAsync(pipe, deadline.Token).ConfigureAwait(false);
            if (launchFrame is not { Kind: Message.Launch } ||
                JsonSerializer.Deserialize<Launch>(launchFrame.Data) is not { RunAsAdministrator: true } launch ||
                !Path.IsPathFullyQualified(launch.App) || !Path.IsPathFullyQualified(launch.Directory))
                throw new InvalidDataException();

            // All children created by this helper join the job before they can run code.
            JobLifetime.ContainCurrentProcess();
            disconnectWatch = WatchDisconnectAsync(lifetimePipe, disconnected, watch.Token);
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, disconnected.Token);
            await using var process = await PtyProcess.StartAsync(launch, startup.Token).ConfigureAwait(false);
            await WriteAsync(pipe, Message.Ready, ReadOnlyMemory<byte>.Empty, startup.Token).ConfigureAwait(false);
            return await RunTerminalAsync(pipe, process, disconnected.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Never put launch arguments, environment variables, or exception details on this channel.
            using var report = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try { await WriteAsync(pipe, Message.Failed, ReadOnlyMemory<byte>.Empty, report.Token).ConfigureAwait(false); }
            catch (Exception) { /* The UI can also detect a closed connection. */ }
            return HostFailure;
        }
        finally
        {
            await watch.CancelAsync().ConfigureAwait(false);
            if (disconnectWatch is not null) await disconnectWatch.ConfigureAwait(false);
        }
    }

    static async Task WatchDisconnectAsync(PipeStream pipe, CancellationTokenSource disconnected, CancellationToken ct)
    {
        try
        {
            // No traffic uses the lifetime pipe. An unexpected byte or EOF ends the session.
            try { await pipe.ReadAsync(new byte[1], ct).ConfigureAwait(false); }
            catch (IOException) { }
            ct.ThrowIfCancellationRequested();
            _ = disconnected.CancelAsync();
            await Task.Delay(TimeSpan.FromSeconds(6), ct).ConfigureAwait(false);
            // A stuck ConPTY operation cannot prevent Windows closing the kill-on-close job.
            Environment.Exit(HostFailure);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    static async Task<int> RunTerminalAsync(PipeStream pipe, PtyProcess process, CancellationToken disconnected)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(disconnected);
        var control = ReceiveControlAsync(pipe, process, lifetime.Token);
        var output = ForwardOutputAsync(pipe, process, lifetime.Token);
        try
        {
            var first = await Task.WhenAny(control, output, process.Exit).ConfigureAwait(false);
            if (first == output)
            {
                await output.ConfigureAwait(false);
                first = await Task.WhenAny(control, process.Exit).ConfigureAwait(false);
            }
            if (first == control)
            {
                try { await control.ConfigureAwait(false); }
                catch (OperationCanceledException) when (disconnected.IsCancellationRequested) { }
                catch (IOException) when (disconnected.IsCancellationRequested) { }
                await process.DisposeAsync().ConfigureAwait(false);
                return await process.Exit.ConfigureAwait(false);
            }

            var code = await process.Exit.ConfigureAwait(false);
            await process.DisposeAsync().ConfigureAwait(false);
            await output.WaitAsync(lifetime.Token).ConfigureAwait(false);
            var data = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(data, code);
            await WriteAsync(pipe, Message.Exit, data, lifetime.Token).ConfigureAwait(false);
            return code;
        }
        finally
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            // Pipe shutdown may race an in-flight operation. The job is released on process exit.
            await ObserveShutdownAsync(control).ConfigureAwait(false);
            await ObserveShutdownAsync(output).ConfigureAwait(false);
        }
    }

    static async Task ObserveShutdownAsync(Task task)
    {
        try { await task.WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false); }
        catch (Exception) { /* Errors from the active branch have already been handled. */ }
    }

    static async Task ReceiveControlAsync(PipeStream pipe, PtyProcess process, CancellationToken ct)
    {
        while (await ReadAsync(pipe, ct).ConfigureAwait(false) is { } frame)
        {
            switch (frame)
            {
                case { Kind: Message.Input }:
                    if (!process.Exit.IsCompleted)
                        await process.WriteBytesAsync(frame.Data, ct).ConfigureAwait(false);
                    break;
                case { Kind: Message.Resize, Data.Length: 8 }:
                    if (!process.Exit.IsCompleted)
                        process.Resize(BinaryPrimitives.ReadInt32LittleEndian(frame.Data),
                            BinaryPrimitives.ReadInt32LittleEndian(frame.Data.AsSpan(4)));
                    break;
                default:
                    throw new InvalidDataException();
            }
        }
    }

    static async Task ForwardOutputAsync(PipeStream pipe, PtyProcess process, CancellationToken ct)
    {
        var raw = process.Output.BaseStream;
        var buffer = new byte[8192];
        while (true)
        {
            int count;
            try { count = await raw.ReadAsync(buffer, ct).ConfigureAwait(false); }
            catch (ObjectDisposedException) when (process.Exit.IsCompletedSuccessfully) { return; }
            catch (IOException e) when (process.Exit.IsCompletedSuccessfully && (e.HResult & 0xffff) is 6 or 109)
            {
                return;
            }
            if (count == 0) return;
            await WriteAsync(pipe, Message.Output, buffer.AsMemory(0, count), ct).ConfigureAwait(false);
        }
    }

    static class JobLifetime
    {
        internal static void ContainCurrentProcess()
        {
            // This handle is deliberately retained by the helper until Windows ends it.
            // Closing it earlier would kill the helper before it can report the exit code.
            var handle = CreateJobObject(IntPtr.Zero, null);
            if (handle == IntPtr.Zero) throw new Win32Exception();
            var limits = new ExtendedLimits { Basic = new BasicLimits { Flags = 0x2000 } };
            if (SetInformationJobObject(handle, 9, in limits, (uint)Marshal.SizeOf<ExtendedLimits>()) &&
                AssignProcessToJobObject(handle, GetCurrentProcess()))
                return;
            var error = new Win32Exception();
            CloseHandle(handle);
            throw error;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimits
        {
            internal long PerProcessUserTime, PerJobUserTime;
            internal uint Flags;
            internal UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            internal uint ActiveProcessLimit;
            internal UIntPtr Affinity;
            internal uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters
        {
            internal ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            internal ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimits
        {
            internal BasicLimits Basic;
            internal IoCounters Io;
            internal UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetInformationJobObject(IntPtr job, int informationClass, in ExtendedLimits limits, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CloseHandle(IntPtr handle);
    }
}
