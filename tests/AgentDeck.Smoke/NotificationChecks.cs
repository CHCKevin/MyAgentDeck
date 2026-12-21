using AgentDeck.Core;
using System.Text.Json;

static class NotificationChecks
{
    static void Check(bool ok)
    {
        if (!ok) throw new Exception("Notification check failed");
    }

    public static void Run()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(dir.FullName, "settings.json");
            var store = new NotificationStore(file);
            var prefs = store.Load();
            Check(prefs.Enabled && prefs.ToastEnabled && prefs.TaskbarFlashEnabled &&
                prefs.Waiting && prefs.Completed && prefs.Failed && !prefs.Interrupted && !prefs.Exited);
            File.WriteAllText(file, """{"other":42}""");
            prefs = prefs with { Enabled = false, Exited = true };
            store.Save(prefs);
            Check(store.Load() == prefs && File.ReadAllText(file).Contains("42"));
            File.WriteAllText(file, "{");
            try { store.Save(prefs); throw new Exception("Overwrote malformed settings"); }
            catch (JsonException) { Check(File.ReadAllText(file) == "{"); }
        }
        finally { dir.Delete(true); }
        Rules();
        Console.WriteLine("Notification checks passed");
    }

    static void Rules()
    {
        long now = 0;
        var prefs = new NotificationSettings();
        var c = new NotificationCoordinator(prefs, () => now);
        var shown = new List<string>();
        var removed = new List<string>();
        var flashes = new List<bool>();
        c.Show += (tag, _, message) => shown.Add(tag);
        c.Remove += removed.Add;
        c.Flash += flashes.Add;
        var a = new SessionKey(Guid.NewGuid(), 1);
        var b = new SessionKey(Guid.NewGuid(), 1);
        void Wait(SessionKey key, bool estimated = true, bool viewed = false) =>
            c.Update(key, "Waiting", estimated, viewed, "同名");
        Wait(a);
        now = 2999;
        Wait(a);
        c.Tick();
        Check(shown.Count == 0);
        now++;
        c.Tick();
        Wait(a, false);
        Check(shown.Count == 1 && c.Find(shown[0]) == a);
        Wait(b);
        now += 2000;
        Wait(b, false);
        Wait(a, false, true);
        Wait(a, false);
        Check(shown.Count == 2 && removed.Single() == shown[0] && flashes.SequenceEqual([true]));
        Check(c.Find(shown[0]) == null && c.Find(shown[1]) == b);
        c.Update(b, "Working", false, false, "");
        Wait(b, false);
        Check(shown.Count == 3 && c.Find(shown[1]) == null);
        c.Forget(b);
        Check(c.Find(shown[2]) == null && !flashes.Last());
        Wait(b);
        c.Configure(prefs with { Enabled = false });
        c.Configure(prefs);
        now += 4000;
        c.Tick();
        Wait(b, false);
        Check(shown.Count == 3);
        c.Forget(a);
        Wait(a);
        Wait(a, true, true);
        now += 4000;
        c.Tick();
        Check(shown.Count == 3);
        c.Update(a, "Failed", false, false, "");
        c.Configure(prefs with { ToastEnabled = false });
        Check(shown.Count == 4 && removed.Count == 4 && flashes.Last());
        c.Clear();
        Check(!flashes.Last());
        c.Configure(prefs);
        c.Update(a, "Exited", false, false, "");
        c.Update(a, "Interrupted", false, false, "");
        Check(shown.Count == 4);
        c.Configure(prefs with { Exited = true, Interrupted = true });
        c.Update(a, "Exited", false, false, "");
        c.Update(a, "Interrupted", false, false, "");
        Check(shown.Count == 6 && c.Find(shown[4]) == null);
        c.Forget(a);
        Wait(a with { Generation = 2 }, false);
        Check(c.Find(shown[5]) == null && c.Find(shown[6])?.Generation == 2);
    }
}
