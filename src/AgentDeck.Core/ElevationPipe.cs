using System.Buffers.Binary;
using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AgentDeck.Core;

[SupportedOSPlatform("windows")]
internal static class ElevationPipe
{
    internal const string Prefix = "AgentDeck.Elevated.";
    internal const string LifetimeSuffix = ".Lifetime";
    internal const int MaxPayload = 256 * 1024;
    internal const int HandshakeSeconds = 20;

    internal enum Message : byte { Launch, Ready, Failed, Input, Resize, Output, Exit }
    internal record Frame(Message Kind, byte[] Data);

    internal static NamedPipeServerStream Create(string name)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new InvalidOperationException("無法取得目前 Windows 帳戶。");
        var security = new PipeSecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        // The same account needs to connect from a different Windows elevation level.
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0, security, HandleInheritability.None);
    }

    internal static void VerifyPeer(PipeStream pipe, int expectedPid)
    {
        uint actualPid;
        var ok = pipe is NamedPipeServerStream
            ? GetNamedPipeClientProcessId(pipe.SafePipeHandle, out actualPid)
            : GetNamedPipeServerProcessId(pipe.SafePipeHandle, out actualPid);
        if (!ok || actualPid != expectedPid) throw new UnauthorizedAccessException("提權程序的連線驗證失敗。");
    }

    internal static void VerifyServerUser(int serverPid)
    {
        using var process = OpenProcess(0x1000, false, serverPid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process.IsInvalid || !OpenProcessToken(process, 8, out var token)) // TOKEN_QUERY
            throw new Win32Exception();
        using (token)
        using (var server = new WindowsIdentity(token.DangerousGetHandle()))
        using (var current = WindowsIdentity.GetCurrent())
        {
            if (server.User is null || server.User != current.User)
                throw new UnauthorizedAccessException("管理員 Session 必須使用相同的 Windows 帳戶。");
        }
        var image = new StringBuilder(32768);
        var size = image.Capacity;
        if (!QueryFullProcessImageName(process, 0, image, ref size) ||
            !string.Equals(image.ToString(), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("無法驗證 AgentDeck 主程序的執行檔。");
    }

    internal static async Task<Frame?> ReadAsync(PipeStream pipe, CancellationToken ct)
    {
        var header = new byte[5];
        var count = await pipe.ReadAsync(header, ct).ConfigureAwait(false);
        if (count == 0) return null;
        await pipe.ReadExactlyAsync(header.AsMemory(count), ct).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
        if (length is < 0 or > MaxPayload || header[0] > (byte)Message.Exit)
            throw new InvalidDataException("提權程序的通訊資料格式錯誤。");
        var data = new byte[length];
        await pipe.ReadExactlyAsync(data, ct).ConfigureAwait(false);
        return new((Message)header[0], data);
    }

    internal static async Task WriteAsync(PipeStream pipe, Message kind, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        if (data.Length > MaxPayload) throw new InvalidDataException("提權程序的通訊資料過長。");
        var buffer = new byte[5 + data.Length];
        buffer[0] = (byte)kind;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1), data.Length);
        data.CopyTo(buffer.AsMemory(5));
        await pipe.WriteAsync(buffer, ct).ConfigureAwait(false);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientPid);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverPid);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, StringBuilder name, ref int size);
}
