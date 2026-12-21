using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentDeck.Core;

public record ConfigPreview(string Path, byte[]? Before, byte[]? After);

public sealed class HookConfigManager(string cli, string file, string executable)
{
    const string Group = "agentdeck-activity";
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };
    public string FileName => file;
    public string Command
    {
        get
        {
            if (executable.IndexOfAny(['"', '$', '%', '!', '\x60', '\r', '\n']) >= 0)
                throw new InvalidOperationException("程式路徑含不支援的命令字元");
            return $"\"{executable.Replace('\\','/')}\" --agentdeck-hook {cli}";
        }
    }

    string Backup => file + ".agentdeck-backup";
    string Absent => Backup + ".absent";
    public bool CanRestore => File.Exists(Backup) || File.Exists(Absent);
    byte[]? Read() => File.Exists(file) ? File.ReadAllBytes(file) : null;

    static JsonObject Parse(byte[]? data)
    {
        if (data == null) return new();
        var text = new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF');
        return JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("設定必須為 JSON 物件");
    }

    JsonObject Handler() => new() { ["type"] = "command", ["command"] = Command };
    JsonObject Entry() => cli == "Antigravity" ? Handler() : new() { ["hooks"] = new JsonArray(Handler()) };
    JsonObject Rules()
    {
        var rules = new JsonObject();
        foreach (var name in HookAdapter.Events(cli)) rules[name] = new JsonArray(Entry());
        return rules;
    }

    public string SessionSettings() => new JsonObject { ["hooks"] = Rules() }.ToJsonString();

    public bool Installed
    {
        get
        {
            var root = Parse(Read());
            if (cli == "Antigravity") return JsonNode.DeepEquals(root[Group], Rules());
            return HookAdapter.Events(cli).All(name => root["hooks"]?[name] is JsonArray a &&
                a.Any(x => JsonNode.DeepEquals(x, Entry())));
        }
    }

    public ConfigPreview Preview(bool enable)
    {
        var before = Read();
        if (!enable && !Installed) throw new IOException("未找到完整的 AgentDeck 整合，保留原設定");
        if (enable && Installed) throw new IOException("已安裝，無須重複寫入");
        var root = Parse(before);
        if (cli == "Antigravity")
        {
            if (root.ContainsKey(Group) && !JsonNode.DeepEquals(root[Group], Rules()))
                throw new IOException("同名群組與預期內容不符，請先檢查設定");
            if (enable) root[Group] = Rules();
            else root.Remove(Group);
        }
        else
        {
            if (!root.ContainsKey("hooks")) root["hooks"] = new JsonObject();
            var hooks = root["hooks"] as JsonObject ?? throw new InvalidDataException("hooks 必須為物件");
            foreach (var name in HookAdapter.Events(cli))
            {
                if (!hooks.ContainsKey(name)) hooks[name] = new JsonArray();
                var list = hooks[name] as JsonArray ?? throw new InvalidDataException(name);
                foreach (var item in list.ToArray())
                {
                    if (JsonNode.DeepEquals(item, Entry())) list.Remove(item);
                    else if (item?.ToJsonString().Contains("--agentdeck-hook", StringComparison.Ordinal) == true)
                        throw new IOException("既有轉接命令與目前版本不符，請先檢查設定");
                }
                if (enable) list.Add(Entry());
                if (list.Count == 0) hooks.Remove(name);
            }
            if (hooks.Count == 0) root.Remove("hooks");
        }
        return new(file, before, JsonSerializer.SerializeToUtf8Bytes(root, Pretty));
    }

    public ConfigPreview Restore()
    {
        if (!CanRestore) throw new IOException("找不到備份");
        var current = Read();
        var saved = File.Exists(Absent) ? null : File.ReadAllBytes(Backup);
        if (!File.Exists(Backup + ".hash") ||
            File.ReadAllText(Backup + ".hash") != Fingerprint(current) + "|" + Fingerprint(saved))
            throw new IOException("設定或備份已變動，停止自動還原");
        Parse(saved);
        return new(file, current, saved);
    }

    static string Fingerprint(byte[]? bytes) => bytes == null ? "absent" :
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));

    public void Apply(ConfigPreview change)
    {
        void Check()
        {
            if (change.Path != file || Fingerprint(Read()) != Fingerprint(change.Before))
                throw new IOException("預覽後設定已變動，請重新檢視");
        }
        Check();
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + "." + Guid.NewGuid() + ".tmp";
        try
        {
            if (change.After != null) File.WriteAllBytes(temp, change.After);
            if (change.Before == null) File.WriteAllText(Absent, "absent");
            else
            {
                File.WriteAllBytes(Backup, change.Before);
                File.Delete(Absent);
            }
            Check();
            if (change.After == null) File.Delete(file);
            else File.Move(temp, file, true);
            File.WriteAllText(Backup + ".hash", Fingerprint(change.After) + "|" + Fingerprint(change.Before));
        }
        finally { File.Delete(temp); }
    }
}
