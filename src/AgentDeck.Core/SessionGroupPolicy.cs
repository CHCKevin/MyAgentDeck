using System.Text.Json.Serialization;

namespace AgentDeck.Core;

[JsonConverter(typeof(JsonStringEnumConverter<SessionGroup>))]
public enum SessionGroup { Attention, Running, Completed, Ready, Stopped }

public sealed record SessionListSettings(bool Grouped, SessionGroup[] Collapsed)
{
    public SessionListSettings() : this(false, []) { }
}

public static class SessionGroupPolicy
{
    public static SessionGroup Classify(string status) => status switch
    {
        "Waiting" or "Failed" => SessionGroup.Attention,
        "Starting" or "Working" => SessionGroup.Running,
        "Completed" => SessionGroup.Completed,
        "未啟動" or "Exited" => SessionGroup.Stopped,
        _ when status.StartsWith("Exited (", StringComparison.Ordinal) => SessionGroup.Stopped,
        _ => SessionGroup.Ready
    };
}
