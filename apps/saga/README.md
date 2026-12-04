# File-attachment saga (W46 — Data management patterns)

A worked implementation of the **Saga pattern** for the Bizcord Messaging domain,
using the orchestration approach. It coordinates a multi-step file-attachment
flow across four simulated services (File, Quota, Message, Channel) with
compensating transactions.

- **Scenario:** *a user sends a file that turns out to be too large.*
- **Design + justification:** [`docs/SAGA.md`](docs/SAGA.md)
- **Messages:** [`Contracts/SagaMessages.cs`](Contracts/SagaMessages.cs)
- **Orchestrator:** [`Saga/FileAttachmentSaga.cs`](Saga/FileAttachmentSaga.cs)
- **State:** [`State/SagaState.cs`](State/SagaState.cs)

## Run

```bash
dotnet run
```

It prints three scenarios: the happy path, a quota failure (one compensation),
and a message-post failure (two compensations, run in reverse).

## About the message bus

The saga is written against `IMessageClient` — the **same interface the
production Messaging service uses for EasyNetQ** (`MessagingService.Messaging`).
`InMemoryMessageClient` is a deterministic stand-in for the broker so the saga
can be demonstrated without RabbitMQ; in production the DI registers the real
EasyNetQ-backed client and the saga code is unchanged.
