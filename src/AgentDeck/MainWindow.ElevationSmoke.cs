using System.IO;
using AgentDeck.Core;

namespace AgentDeck;

public partial class MainWindow
{
    static void RunElevationSmokeChecks()
    {
        var directory = Directory.CreateTempSubdirectory("AgentDeck-elevation-");
        var settingsPath = Path.Combine(directory.FullName, "settings.json");
        var sessionsPath = Path.Combine(directory.FullName, "sessions.json");
        try
        {
            var settings = new SettingsStore(settingsPath);
            if (!settings.LoadDefaultRunAsAdministrator())
                throw new Exception("Fresh installation did not default to administrator sessions");

            File.WriteAllText(settingsPath, """{"notifications":{"enabled":false},"sessionList":{"grouped":true,"collapsed":[]}}""");
            if (!settings.LoadDefaultRunAsAdministrator())
                throw new Exception("Legacy settings did not default to administrator sessions");
            settings.SaveDefaultRunAsAdministrator(false);
            if (new SettingsStore(settingsPath).LoadDefaultRunAsAdministrator() || settings.Load().Enabled ||
                !settings.LoadList().Grouped)
                throw new Exception("Saving session elevation did not preserve existing settings");
            settings.Save(settings.Load() with { Enabled = true });
            settings.SaveList(settings.LoadList() with { Grouped = false });
            if (settings.LoadDefaultRunAsAdministrator())
                throw new Exception("An unrelated setting reset the session elevation default");
            settings.SaveDefaultRunAsAdministrator(true);
            if (!new SettingsStore(settingsPath).LoadDefaultRunAsAdministrator())
                throw new Exception("Re-enabled session elevation did not persist");

            File.WriteAllText(sessionsPath, """
                [{"name":"Legacy","cliType":"Shell","workingDir":"C:/","command":"pwsh","args":[],"badgeColor":"#FFFFFF"}]
                """);
            var store = new SessionStore(sessionsPath);
            var legacy = store.Load().Single();
            if (legacy.RunAsAdministrator != null)
                throw new Exception("Legacy session unexpectedly has an explicit elevation choice");

            store.SaveProfiles([legacy, legacy with { RunAsAdministrator = false }, legacy with { RunAsAdministrator = true }]);
            var restored = store.Load();
            bool?[] expected = [null, false, true];
            if (!restored.Select(p => p.RunAsAdministrator).SequenceEqual(expected))
                throw new Exception("Session elevation choice did not round-trip");

            foreach (var defaultValue in new[] { false, true })
            {
                var dialog = new NewSession(restored, defaultValue);
                try
                {
                    for (var i = 0; i < restored.Length; i++)
                    {
                        dialog.Profiles.SelectedIndex = i;
                        if (dialog.AdministratorBox.IsChecked != (expected[i] ?? defaultValue))
                            throw new Exception("New session did not reflect the selected elevation preference");
                    }
                }
                finally { dialog.Close(); }
            }

            var template = legacy with { CliType = "Custom", Command = "cmd.exe", RunAsAdministrator = true };
            foreach (var profile in restored)
            {
                var switched = SessionManager.SwitchTarget(new SessionTab(profile), template);
                if (switched.RunAsAdministrator != profile.RunAsAdministrator)
                    throw new Exception("Switching CLI replaced the session elevation choice");
            }
        }
        finally
        {
            File.Delete(settingsPath);
            File.Delete(sessionsPath);
            directory.Delete();
        }
    }
}
