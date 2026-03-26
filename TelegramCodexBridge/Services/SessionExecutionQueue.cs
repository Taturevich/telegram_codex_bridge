using System.Threading.Channels;
using TelegramCodexBridge.Models;

namespace TelegramCodexBridge.Services;

public sealed class SessionExecutionQueue
{
    private readonly Channel<SessionExecutionRequest> _channel = Channel.CreateUnbounded<SessionExecutionRequest>(
        new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

    public ValueTask EnqueueAsync(SessionExecutionRequest request, CancellationToken cancellationToken)
    {
        return _channel.Writer.WriteAsync(request, cancellationToken);
    }

    public IAsyncEnumerable<SessionExecutionRequest> ReadAllAsync(CancellationToken cancellationToken)
    {
        return _channel.Reader.ReadAllAsync(cancellationToken);
    }
}
