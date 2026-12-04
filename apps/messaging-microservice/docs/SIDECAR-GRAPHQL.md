# Maintainability (W47) — sidecar + GraphQL

Two decoupling patterns added to the Messaging microservice without touching its
domain logic.

## Task 01 — Sidecar for logging (Fluentd)

The service keeps writing logs to **stdout** exactly as before. A **Fluentd
sidecar** collects those logs and forwards them (to its own console here,
standing in for a central log system) — so log-shipping details are decoupled
from the business code.

- `fluentd/fluent.conf` — a `forward` source on `24224`, everything matched to
  `stdout`.
- `docker-compose.yml` — the `messaging-service` uses Docker's `fluentd` logging
  driver (`fluentd-address: localhost:24224`, `tag: messaging-service`) and
  `depends_on: fluentd`; a `fluentd` service (image `fluent/fluentd`) publishes
  `24224` and mounts the config.

Verify:

```bash
docker compose up -d --build
curl -s localhost:8080/health
docker compose logs fluentd --tail 20      # messaging-service records appear here
```

The output shows records tagged `messaging-service` with the original
`container_name` and `source: stdout` — i.e. the sidecar is reading the
service's logs, not the service writing to Fluentd directly.

> Note: the course example tails `/var/lib/docker/containers/*/*.log`. That path
> only exists on a Linux host; on macOS (Docker Desktop) it lives inside the VM.
> The `fluentd` logging-driver approach above is portable and achieves the same
> decoupling, so it is used here.

## Task 02 — GraphQL presentation layer (HotChocolate)

A GraphQL endpoint at `/graphql` sits **on top of the existing repository
layer** — it reuses `IChannelRepository`, `IMessageRepository` and
`IChannelMemberRepository` unchanged, so the core domain and the REST contract
are untouched. This is the BFF idea: the UI gets a query shape tailored to it
(fetch a channel plus its messages and members in one round trip) instead of
several REST calls.

- `GraphQL/MessagingGraphQL.cs` — `MessagingQuery` (`channels`, `channel`,
  `messages`, `members`) and `MessagingMutation` (`createChannel`,
  `postMessage`).
- `Program.cs` — `AddGraphQLServer().AddQueryType<MessagingQuery>()
  .AddMutationType<MessagingMutation>()` + `app.MapGraphQL()`.

Verify:

```bash
curl -s localhost:8080/graphql -H 'Content-Type: application/json' \
  -d '{"query":"mutation { createChannel(name:\"general\", description:\"Main\") { id name } }"}'
curl -s localhost:8080/graphql -H 'Content-Type: application/json' \
  -d '{"query":"{ channels { id name } }"}'
```

`postMessage` publishes the same `MessageCreated` event the REST endpoint does —
the presentation layer changes *who is asking*, not what the service does.

## Why both live together

A sidecar (cross-cutting concern, out-of-process) and a BFF-style GraphQL layer
(client-shaped API, in-process) both exist to keep the core service free of
concerns that are not its job. Neither changed a single domain rule.
