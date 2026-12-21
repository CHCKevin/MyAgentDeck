using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentDeck.Core;

public sealed record NotificationSettings(
    bool Enabled = true, bool ToastEnabled = true, bool TaskbarFlashEnabled = true,
    bool Waiting = true, bool Completed = true, bool Failed = true,
    bool Interrupted = false, bool Exited = false, int EstimatedDelaySeconds = 3);

public sealed class SettingsStore(string path)
{
    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true
    };

    JsonObject Read()
    {
        try { return JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new JsonException(); }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
    }

    static NotificationSettings Parse(JsonObject root)
    {
        if (!root.TryGetPropertyValue("notifications", out var node)) return new();
        var result = node?.Deserialize<NotificationSettings>(Options);
        return result is { EstimatedDelaySeconds: >= 0 } ? result : throw new JsonException();
    }

    public NotificationSettings Load() => Parse(Read());

    static SessionListSettings ParseList(JsonObject root)
    {
        if (!root.TryGetPropertyValue("sessionList", out var node)) return new();
        var view = node?.Deserialize<SessionListSettings>(Options);
        if (view?.Collapsed == null || !view.Collapsed.All(Enum.IsDefined)) throw new JsonException();
        return view;
    }

    public SessionListSettings LoadList() => ParseList(Read());

    public void SaveList(SessionListSettings view)
    {
        var root = Read();
        _ = ParseList(root);
        root["sessionList"] = JsonSerializer.SerializeToNode(view, Options);
        Write(root);
    }

    public void Save(NotificationSettings settings)
    {
        var root = Read();
        _ = Parse(root);
        root["notifications"] = JsonSerializer.SerializeToNode(settings, Options);
        Write(root);
    }

    void Write(JsonObject root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, root.ToJsonString(Options));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
