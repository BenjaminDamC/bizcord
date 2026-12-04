using EasyNetQ;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace MessagingService.Messaging;

/// <summary>
/// EasyNetQ-backed <see cref="IMessageClient"/> with resilience on the publish
/// path. A message is first persisted by the caller and then published as a
/// best-effort event; if the broker is down or slow the publish must not take
/// the request down with it.
///
/// Resilience pipeline (outermost first):
///   retry (3 attempts, exponential backoff + jitter)
///   -> circuit breaker (opens after repeated failures, cools down)
///   -> timeout (5 s)
/// and a fallback that logs and continues, because the message is already stored.
/// </summary>
public class MessageClient : IMessageClient
{
    private readonly IBus _bus;
    private readonly ILogger<MessageClient> _logger;
    private readonly ResiliencePipeline _publishPipeline;

    public MessageClient(IBus bus, ILogger<MessageClient> logger)
    {
        _bus = bus;
        _logger = logger;

        _publishPipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = 3,
                Delay = TimeSpan.FromMilliseconds(200),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                OnRetry = args =>
                {
                    _logger.LogWarning(
                        "Broker publish retry {Attempt}/{Max} in {Delay}ms",
                        args.AttemptNumber + 1, 3, args.RetryDelay.TotalMilliseconds);
                    return ValueTask.CompletedTask;
                },
            })
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                FailureRatio = 0.5,
                MinimumThroughput = 3,
                SamplingDuration = TimeSpan.FromSeconds(10),
                BreakDuration = TimeSpan.FromSeconds(30),
                OnOpened = args =>
                {
                    _logger.LogWarning("Broker publish circuit breaker OPENED for {Break}s; failing fast", args.BreakDuration.TotalSeconds);
                    return ValueTask.CompletedTask;
                },
                OnClosed = args =>
                {
                    _logger.LogInformation("Broker publish circuit breaker reset");
                    return ValueTask.CompletedTask;
                },
            })
            .AddTimeout(TimeSpan.FromSeconds(5))
            .Build();
    }

    public async Task PublishAsync<T>(T message) where T : class
    {
        try
        {
            await _publishPipeline.ExecuteAsync(
                async ct => await _bus.PubSub.PublishAsync(message, ct),
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Fallback: the message is already persisted by the caller, so a
            // failed publish must not fail the request. Log and continue.
            _logger.LogError(ex,
                "Failed to publish {MessageType} to the broker after retries; continuing without the event",
                typeof(T).Name);
        }
    }

    public Task SubscribeAsync<T>(string subscriptionId, Func<T, Task> handler) where T : class
        => _bus.PubSub.SubscribeAsync(subscriptionId, handler);
}
