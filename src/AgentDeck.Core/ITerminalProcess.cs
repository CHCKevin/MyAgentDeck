using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("AgentDeck.Smoke")]

namespace AgentDeck.Core;

internal interface ITerminalProcess : IAsyncDisposable
{
    TextReader Output { get; }
    Task<int> Exit { get; }
    bool IsElevated { get; }
    Task WriteAsync(string text, CancellationToken ct = default);
    void Resize(int cols, int rows);
}
