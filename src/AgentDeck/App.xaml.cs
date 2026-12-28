using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AgentDeck;

public partial class App : Application
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    void DarkCaption(object sender, EventArgs e)
    {
        if (SystemParameters.HighContrast) return;
        const int UseImmersiveDarkMode = 20;
        int enabled = 1;
        DwmSetWindowAttribute(new WindowInteropHelper((Window)sender).Handle,
            UseImmersiveDarkMode, ref enabled, sizeof(int));
    }
}

internal static class Entry
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--agentdeck-elevated", ..])
            return Core.ElevatedHost.RunAsync(args).GetAwaiter().GetResult();
        if (args is ["--agentdeck-hook", ..])
        {
            if (args.Length != 2 || Environment.GetEnvironmentVariable("AGENTDECK_CLI") != args[1]) return 0;
            try
            {
                Task.Run(() => Core.HookAdapter.ForwardAsync(args[1],
                    Environment.GetEnvironmentVariable("AGENTDECK_PORT"),
                    Environment.GetEnvironmentVariable("AGENTDECK_TOKEN"),
                    Console.OpenStandardInput())).Wait(TimeSpan.FromMilliseconds(750));
            }
            catch (Exception) { /* Never emit payloads or affect the caller's decision. */ }
            return 0;
        }
        if (args.Contains("--toast-probe"))
        {
            using var service = new WindowsToastService();
            var result = service.ProbeAsync().GetAwaiter().GetResult();
            System.IO.File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "toast-probe.log"), result);
            return result.Contains("present=True; removed=True") ? 0 : 1;
        }
        if (args.Any(a => a.StartsWith("----AppNotificationActivated:", StringComparison.OrdinalIgnoreCase)))
        {
            using var service = new WindowsToastService();
            service.ForwardActivation();
            return 0;
        }
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
