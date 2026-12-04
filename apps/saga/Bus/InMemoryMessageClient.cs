namespace Saga.Bus;

// The same interface the production Messaging service uses for EasyNetQ
// (MessagingService.Messaging.IMessageClient). The saga is written against this
// abstraction, so swapping the in-memory bus below for the real RabbitMQ-backed
// client is a one-line DI change.
public interface IMessageClient
{
    Task PublishAsync<T>(T message) where T : class;
    Task SubscribeAsync<T>(string subscriptionId, Func<T, Task> handler) where T : class;
}

// In-memory stand-in for the broker: publish dispatches straight to the
// registered subscribers, in order. Deterministic and dependency-free, which is
// exactly what a demonstration needs.
public sealed class InMemoryMessageClient : IMessageClient
{
    private readonly Dictionary<Type, List<Func<object, Task>>> _handlers = new();

    public Task SubscribeAsync<T>(string subscriptionId, Func<T, Task> handler) where T : class
    {
        if (!_handlers.TryGetValue(typeof(T), out var list))
            _handlers[typeof(T)] = list = new List<Func<object, Task>>();
        list.Add(message => handler((T)message));
        return Task.CompletedTask;
    }

    public async Task PublishAsync<T>(T message) where T : class
    {
        if (!_handlers.TryGetValue(typeof(T), out var list) || list.Count == 0)
            return;
        foreach (var handler in list.ToArray())
            await handler(message);
    }
}
