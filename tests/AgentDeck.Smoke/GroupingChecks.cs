using AgentDeck.Core;
using System.Text.Json;
using static AgentDeck.Core.SessionGroup;

static class GroupingChecks
{
    public static void Run()
    {
        string[] states = ["Waiting", "Failed", "Working", "Starting", "Completed", "Idle",
            "Interrupted", "Unknown", "狀態未明", "未啟動", "Exited (0)", "Exited"];
        SessionGroup[] expected = [Attention, Attention, Running, Running, Completed, Ready,
            Ready, Ready, Ready, Stopped, Stopped, Stopped];
        if (!states.Select(SessionGroupPolicy.Classify).SequenceEqual(expected))
            throw new Exception("Incorrect session grouping");

        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(dir.FullName, "settings.json");
            var store = new SettingsStore(file);
            if (store.LoadList() is not { Grouped: false, Collapsed.Length: 0 })
                throw new Exception("Unexpected initial view");
            store.Save(new NotificationSettings(Enabled: false));
            store.SaveList(new(true, [Ready, Stopped]));
            if (store.Load().Enabled) throw new Exception("Lost notification settings");
            store.Save(new NotificationSettings());
            var view = store.LoadList();
            if (!view.Grouped || !view.Collapsed.SequenceEqual([Ready, Stopped]))
                throw new Exception("Lost sidebar settings");
            File.WriteAllText(file, """{"sessionList":{"collapsed":null}}""");
            try { store.SaveList(new()); throw new Exception("Overwrote damaged preferences"); }
            catch (JsonException) { }
        }
        finally { dir.Delete(true); }
        Console.WriteLine("Grouping checks passed");
    }
}
