# Synopsis experiment — retry amplification (W50)

Small .NET 9 / Polly 8 experiment for the System Integration synopsis
*"Retry amplification during a slow dependency"*.

## Run

```bash
dotnet run
```

It prints a summary for two client policies driven by the same controlled load
(15 requests/second for 6 seconds) against a simulated recommendation service
that slows from 20 ms to 600 ms after one second:

- **A — plain retry**: 4 attempts (3 retries), 100 ms exponential backoff,
  200 ms timeout per attempt, no circuit breaker.
- **B — bounded retry + circuit breaker + fallback**: same retry and timeout,
  plus a circuit breaker (failure ratio 0.5, minimum throughput 5, 3 s break)
  and a fallback that returns a neutral recommendation.

Measures downstream call count (amplification), client latency p50/p95, outcome
counts and when the breaker first opened.

The pipeline structure mirrors the real Messaging microservice pipeline in
`apps/messaging-microservice/src/MessagingService/Messaging/MessageClient.cs`
(retry → circuit breaker → timeout → fallback), with timings scaled down so a
short run can exercise the breaker.

Full write-up: the synopsis document (Obsidian vault, `Deliverables/`).
