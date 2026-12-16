using System.Diagnostics;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;

// ---------------------------------------------------------------------------
// Synopsis experiment: "Retries turn a small outage into a bigger one".
//
// A recommendation service becomes slow during checkout (20 ms -> 600 ms).
// Two client policies are driven by the same controlled load (15 req/s for 6 s):
//
//   A. Simple retry  : 4 attempts, 200 ms timeout per attempt, NO circuit breaker
//   B. Bounded retry : same retry + timeout, PLUS a circuit breaker and a fallback
//
// Every attempt that times out still reaches the downstream, so the call counter
// shows whether retries amplify load.
// ---------------------------------------------------------------------------

var results = new List<string>();
results.Add(await RunScenarioAsync("A. Simple retry (4 attempts, 200 ms timeout, no circuit breaker)", useCircuitBreaker: false));
results.Add(await RunScenarioAsync("B. Bounded retry + timeout + circuit breaker + fallback", useCircuitBreaker: true));

Console.WriteLine();
Console.WriteLine("=== SUMMARY ===");
foreach (var line in results) Console.WriteLine(line);

static async Task<string> RunScenarioAsync(string name, bool useCircuitBreaker)
{
    var downstream = new Downstream();
    double breakerOpenedAt = -1;
    var sw = Stopwatch.StartNew();

    var builder = new ResiliencePipelineBuilder()
        .AddRetry(new RetryStrategyOptions
        {
            MaxRetryAttempts = 3,
            Delay = TimeSpan.FromMilliseconds(100),
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = false,
        });

    if (useCircuitBreaker)
    {
        builder = builder.AddCircuitBreaker(new CircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,
            MinimumThroughput = 5,
            SamplingDuration = TimeSpan.FromSeconds(10),
            BreakDuration = TimeSpan.FromSeconds(3),
            OnOpened = _ =>
            {
                if (breakerOpenedAt < 0) breakerOpenedAt = sw.Elapsed.TotalSeconds;
                return default;
            },
        });
    }

    var pipeline = builder
        .AddTimeout(TimeSpan.FromMilliseconds(ExperimentConfig.AttemptTimeoutMs))
        .Build();

    var latenciesMs = new List<double>();
    var gate = new object();
    int ok = 0, fallback = 0, error = 0;
    int total = (int)(ExperimentConfig.RequestsPerSecond * ExperimentConfig.RunSeconds);
    var tasks = new List<Task>();

    for (int i = 0; i < total; i++)
    {
        var due = TimeSpan.FromSeconds(i / (double)ExperimentConfig.RequestsPerSecond);
        var wait = due - sw.Elapsed;
        if (wait > TimeSpan.Zero) await Task.Delay(wait);

        tasks.Add(Task.Run(async () =>
        {
            var t = Stopwatch.StartNew();
            string outcome;
            try
            {
                await pipeline.ExecuteAsync(async ct => await downstream.RecommendAsync(ct), CancellationToken.None);
                outcome = "ok";
            }
            catch
            {
                outcome = useCircuitBreaker ? "fallback" : "error";
            }
            t.Stop();
            lock (gate)
            {
                latenciesMs.Add(t.Elapsed.TotalMilliseconds);
                if (outcome == "ok") ok++;
                else if (outcome == "fallback") fallback++;
                else error++;
            }
        }));
    }

    await Task.WhenAll(tasks);

    latenciesMs.Sort();
    double P(double q) => latenciesMs.Count == 0 ? 0 : latenciesMs[Math.Min(latenciesMs.Count - 1, (int)Math.Ceiling(q * latenciesMs.Count) - 1)];

    return $" {name}\n" +
           $"   client requests  : {total}\n" +
           $"   downstream calls : {downstream.Calls}  (amplification: {(double)downstream.Calls / total:F1}x per client request)\n" +
           $"   client latency   : p50={P(0.50):F0} ms  p95={P(0.95):F0} ms\n" +
           $"   outcomes         : ok={ok}  fallback={fallback}  error={error}\n" +
           $"   circuit breaker  : {(breakerOpenedAt < 0 ? "never opened" : $"first opened at {breakerOpenedAt:F2} s")}";
}

sealed class Downstream
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _calls;

    public long Calls => Interlocked.Read(ref _calls);

    private int LatencyMs => _clock.Elapsed.TotalSeconds < ExperimentConfig.OutageStartsAtSeconds
        ? ExperimentConfig.HealthyLatencyMs
        : ExperimentConfig.SlowLatencyMs;

    public async Task<string> RecommendAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        await Task.Delay(LatencyMs, ct);
        return "recommendation";
    }
}

// Constants shared by the top-level program and the Downstream type.
internal static class ExperimentConfig
{
    public const int RequestsPerSecond = 15;
    public const double RunSeconds = 6;
    public const int AttemptTimeoutMs = 200;
    public const int HealthyLatencyMs = 20;
    public const int SlowLatencyMs = 600;
    public const double OutageStartsAtSeconds = 1.0;
}
