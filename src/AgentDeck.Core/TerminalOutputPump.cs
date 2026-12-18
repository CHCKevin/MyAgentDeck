using System.Threading.Channels;

namespace AgentDeck.Core;

public record SessionKey(Guid Id, int Generation);
public record OutputBatch(SessionKey Key, long Sequence, string Data);

public static class TerminalOutputPump
{
    // One independent queue per generation. The sink completes only after xterm acknowledges.
    public static async Task RunAsync(TextReader source, SessionKey key,
        Func<OutputBatch, CancellationToken, Task> send, CancellationToken ct, Task? processExit = null)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var queue = Channel.CreateBounded<string>(new BoundedChannelOptions(64)
        {
            SingleReader = true,
            SingleWriter = true
        });
        var producer = Task.Run(async () =>
        {
            var chars = new char[4096];
            try
            {
                while (await source.ReadAsync(chars, stop.Token) is > 0 and var n)
                    await queue.Writer.WriteAsync(new string(chars, 0, n), stop.Token);
                queue.Writer.TryComplete();
            }
            // Closing ConPTY can release the native handle while a final read is pending.
            // Only the reader may interpret ERROR_INVALID_HANDLE / ERROR_BROKEN_PIPE as EOF.
            catch (ObjectDisposedException) when (processExit?.IsCompletedSuccessfully == true)
            {
                queue.Writer.TryComplete();
            }
            catch (IOException e) when (processExit?.IsCompletedSuccessfully == true &&
                                        (e.HResult & 0xffff) is 6 or 109)
            {
                queue.Writer.TryComplete();
            }
            catch (Exception error) { queue.Writer.TryComplete(error); }
        });

        try
        {
            long seq = 0;
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(16));
            var data = new System.Text.StringBuilder();
            while (await queue.Reader.WaitToReadAsync(ct))
            {
                await timer.WaitForNextTickAsync(ct);
                while (data.Length <= 12288 && queue.Reader.TryRead(out var chunk))
                    data.Append(chunk);
                int length = data.Length;
                if (char.IsHighSurrogate(data[length - 1])) length--;
                if (length == 0) continue;
                var batch = new OutputBatch(key, ++seq, data.ToString(0, length));
                data.Remove(0, length);
                await send(batch, ct).WaitAsync(ct);
            }
        }
        finally
        {
            stop.Cancel();
            // The owner must close the PTY to release any pending native read.
            if (producer.IsCompleted) await producer;
        }
    }
}
