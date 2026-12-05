using System.Text.Json;
using System.Threading.Channels;

namespace HomeDomotic.Application;

public interface IAutomationEventBus
{
    void Publish(string kind, object payload, string? key = null);
    IAsyncEnumerable<AutomationEvent> ReadAllAsync(CancellationToken token);
}

public sealed class AutomationEventBus : IAutomationEventBus
{
    private readonly Channel<AutomationEvent> queue = Channel.CreateUnbounded<AutomationEvent>(
        new UnboundedChannelOptions { SingleReader = true });

    public void Publish(string kind, object payload, string? key = null) =>
        queue.Writer.TryWrite(new(kind, JsonSerializer.SerializeToElement(payload),
            key ?? Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow));

    public IAsyncEnumerable<AutomationEvent> ReadAllAsync(CancellationToken token) =>
        queue.Reader.ReadAllAsync(token);
}
