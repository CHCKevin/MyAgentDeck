namespace AgentDeck;

public partial class App : System.Windows.Application { }

internal static class Entry
{
    [STAThread]
    public static int Main(string[] args)
    {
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
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
