using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgentDeck;

public record Profile(string Name, string CliType, string WorkingDir, string Command, string[] Args, string BadgeColor);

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
        var list = JsonSerializer.Deserialize<Profile[]>(File.ReadAllText(file), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (list is not { Length: > 0 } || list.Any(p => p == null ||
            new[] { p.Name, p.CliType, p.Command, p.WorkingDir }.Any(string.IsNullOrWhiteSpace)
            || p.Args == null || p.Args.Any(a => a == null)
            || !Regex.IsMatch(p.BadgeColor ?? "", "^#[0-9a-fA-F]{6}$")))
            throw new InvalidDataException(file + " 格式不正確");
        return list.Select(p => p with { WorkingDir = Environment.ExpandEnvironmentVariables(p.WorkingDir) }).ToArray();
    }
}
