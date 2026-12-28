using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgentDeck;

public record Profile(string Name, string CliType, string WorkingDir, string Command, string[] Args, string BadgeColor,
    bool? UseDirectoryName = null, bool? RunAsAdministrator = null)
{
    // Older sessions stored the template name and user label in the same field.
    string DefaultName => CliType switch
    {
        "Codex" => "Codex CLI", "Claude" => "Claude Code", "Antigravity" => "Antigravity CLI",
        "Shell" => "PowerShell", "Custom" => "自訂", _ => CliType
    };

    internal string CustomName => (UseDirectoryName ?? (Name == DefaultName || Name == CliType)) ? "" : Name;

    internal string DirectoryLabel
    {
        get
        {
            var path = WorkingDir.TrimEnd('\\', '/');
            var leaf = Path.GetFileName(path);
            return string.IsNullOrEmpty(leaf) ? path : leaf;
        }
    }

    public Profile WithLabel(string label) => string.IsNullOrWhiteSpace(label)
        ? this with { Name = DefaultName, UseDirectoryName = true }
        : this with { Name = label.Trim(), UseDirectoryName = false };
}

static class ProfileStore
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "AgentDeck");

    public static Profile[] Load()
    {
        Directory.CreateDirectory(Root);
        var file = Path.Combine(Root, "profiles.json");
        if (!File.Exists(file))
        {
            var temp = file + Guid.NewGuid() + ".tmp";
            File.Copy(Path.Combine(AppContext.BaseDirectory, "profiles.default.json"), temp);
            try { File.Move(temp, file); }
            catch (IOException) when (File.Exists(file)) { File.Delete(temp); }
        }
        return Read(file, false).Select(p => p with { WorkingDir = Environment.ExpandEnvironmentVariables(p.WorkingDir) }).ToArray();
    }

    internal static Profile[] Read(string file, bool allowEmpty)
    {
        var list = JsonSerializer.Deserialize<Profile[]>(File.ReadAllText(file), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (list == null || (!allowEmpty && list.Length == 0) || list.Any(p => p == null ||
            new[] { p.Name, p.CliType, p.Command, p.WorkingDir }.Any(string.IsNullOrWhiteSpace)
            || p.Args == null || p.Args.Any(a => a == null)
            || !Regex.IsMatch(p.BadgeColor ?? "", "^#[0-9a-fA-F]{6}$")))
            throw new InvalidDataException(file + " 格式不正確");
        return list;
    }
}

sealed class SessionStore(string file)
{
    public Profile[] Load() => File.Exists(file) ? ProfileStore.Read(file, true) : [];

    public void Save(IEnumerable<SessionTab> tabs) => SaveProfiles(tabs.Where(t => !t.Closing).Select(t => t.Profile));

    public void SaveProfiles(IEnumerable<Profile> profiles)
    {
        var temp = file + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(profiles, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            File.Move(temp, file, true);
        }
        finally { File.Delete(temp); }
    }
}
