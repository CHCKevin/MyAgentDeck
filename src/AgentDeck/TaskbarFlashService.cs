using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AgentDeck;

internal static class TaskbarFlashService
{
    [StructLayout(LayoutKind.Sequential)]
    struct FlashInfo
    {
        public uint Size;
        public IntPtr Handle;
        public uint Flags, Count, Timeout;
    }

    [DllImport("user32.dll")]
    static extern bool FlashWindowEx(ref FlashInfo info);

    public static void Set(Window window, bool enabled)
    {
        const uint Tray = 2, Timer = 4;
        var info = new FlashInfo
        {
            Size = (uint)Marshal.SizeOf<FlashInfo>(),
            Handle = new WindowInteropHelper(window).Handle,
            Flags = enabled ? Tray | Timer : 0
        };
        if (info.Handle != IntPtr.Zero) FlashWindowEx(ref info);
    }
}
