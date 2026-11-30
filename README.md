# Bizcord

A business communication platform (Slack/Discord-style), built as a set of
microservices. This is the System Integration (E2026) project.

- `docs/` — analysis & design: domains, service boundaries, data ownership, interactions, API gateway
- `apps/` — the services themselves (added one at a time):
  - `apps/messaging-microservice/` — the Messaging microservice (CA#1)
  - `apps/api-gateway/` — the Ocelot API gateway (CA#2, Task 1)

## What Bizcord is

Users belong to a workspace, chat in channels and direct messages, share files,
and get notified about activity. The platform is split into independently
deployable services that talk to each other over REST and RabbitMQ.

## Docs

- [`docs/architecture.md`](docs/architecture.md) — domains, responsibilities, boundaries, data ownership
- [`docs/interactions.md`](docs/interactions.md) — how the services communicate (sync vs async)
- [`docs/api-gateway.md`](docs/api-gateway.md) — the Ocelot API gateway (routing + auth) and how to run/verify it
