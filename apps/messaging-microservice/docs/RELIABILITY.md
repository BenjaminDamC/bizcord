# Reliability (W44) — MessagingService

## Task 01 — failure points

The Messaging service has one external dependency — RabbitMQ (via EasyNetQ) —
plus in-memory repositories. The failure points:

| # | Failure point | Impact |
|---|---|---|
| 1 | **Message publish fails** (`PublishAsync` throws when the broker is down) | `POST /channels/{id}/messages` returns 500 even though the message was already persisted — the whole request fails because of a best-effort side effect. |
| 2 | **No timeout on broker calls** | a slow/hung broker can block the request thread. |
| 3 | **Broker unavailable at startup** | the startup `SubscribeAsync` needs a live broker before the service serves traffic. |

## Task 02 — reliability measures

Implemented in `Messaging/Messaging/MessageClient.cs` with **Polly** (v8), on the
publish path — the most critical, since it is on the hot write path.

| Failure point | Pattern | Policy |
|---|---|---|
| Publish fails transiently | **Retry** | 3 attempts, exponential backoff (200 ms base) + jitter |
| Broker down for longer | **Circuit breaker** | opens at ≥50% failures over a 10 s window, breaks 30 s, then half-opens |
| Broker hangs | **Timeout** | 5 s per attempt |
| Publish still fails | **Fallback** | log + continue — the message is already persisted, so the request still succeeds |

Layering (outermost first): `retry → circuit breaker → timeout`, with the
fallback as a `catch` around the pipeline. The circuit breaker is *inside* the
retry so a tripped breaker short-circuits quickly instead of retrying into a dead
broker.

**Why the message client layer?** The resilience sits on the port
(`IMessageClient`), not in the HTTP handler — every caller of the broker gets the
same behaviour without duplicating policy code, and the abstraction keeps EasyNetQ
swappable.

## Testing / simulation

1. **Happy path** — with RabbitMQ up, `POST /channels/{id}/messages` returns 201
   and the `MessageCreated` event is published.
2. **Broker down** — `docker compose stop rabbitmq`, then POST the same message:
   the request still returns 201 (message persisted), the log shows three retry
   warnings, the circuit breaker opening, and the fallback error. No 500.
3. **Recovery** — `docker compose start rabbitmq`; after the 30 s break the
   circuit half-opens, a publish succeeds, and the breaker resets.
