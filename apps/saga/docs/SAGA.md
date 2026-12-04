# Saga pattern (W46) — file attachment flow

**Scenario chosen:** *"A user sends a file that turns out to be too large"* (W46
scenario 2) — the most messaging-centric of the five, and the one where the
"what does undo actually mean?" question is sharpest (a message that already
reached users cannot be un-shown).

## The flow

A user attaches a file to a message. Four services are involved: File, Quota,
Message and Channel. The file is stored *temporarily*, quota is *reserved*, the
message is *posted*, and the channel's activity is *touched*.

| Step | Started by | Success event | Failure event | Compensating action |
|---|---|---|---|---|
| 1 Store temp file | `StoreTempFile` | `FileStored` | `FileStoreFailed` | `DeleteTempFile` (nothing to compensate yet if 1 fails) |
| 2 Reserve quota | `ReserveQuota` | `QuotaReserved` | `QuotaExceeded` | `ReleaseQuota` |
| 3 Post message | `PostMessageWithAttachment` | `MessagePosted` | `MessagePostFailed` | `DeleteMessage` (plus release quota + delete file) |
| 4 Update channel activity | `UpdateChannelActivity` | `ChannelActivityUpdated` (saga complete) | `ChannelActivityUpdateFailed` | none — the activity timestamp can be reverted, see note |

Compensations always run in **reverse order** of the steps that had already
completed, so the system unwinds to its pre-saga state.

## Messages

Every transition is a message in `Contracts/SagaMessages.cs`, and every message
carries `SagaId` — that is how the stateless handlers correlate a message back to
one saga instance.

- **Commands** (tell a service to act): `InitiateFileAttachment`, `StoreTempFile`,
  `DeleteTempFile`, `ReserveQuota`, `ReleaseQuota`, `PostMessageWithAttachment`,
  `DeleteMessage`, `UpdateChannelActivity`, `RevertChannelActivity`.
- **Events** (something happened): `FileStored`, `FileStoreFailed`,
  `QuotaReserved`, `QuotaExceeded`, `MessagePosted`, `MessagePostFailed`,
  `ChannelActivityUpdated`, `ChannelActivityUpdateFailed`.

## Saga state

`State/SagaState.cs` — `FileAttachmentSagaState` is keyed by `SagaId` and records
which steps have completed (`FileStored`, `QuotaReserved`, `MessagePosted`), the
identifiers needed to compensate them (the temp file name, the quota amount, the
posted `MessageId`), whether the saga `IsCompleted`/`IsFailed`, and the list of
`CompensationsRun`.

Handlers are stateless: each one loads the state, acts, and saves it. Without
persisted state a `QuotaExceeded` event could not know which temp file to delete.

## Approach — orchestration

One class, `Saga/FileAttachmentSaga.cs`, subscribes to **every** message in the
flow and decides the next step or the compensation from the persisted state. The
four services only do their local work and report; none of them knows it is part
of a saga.

**Why orchestration here.** The flow has a clear owner and a single ordered
sequence with several rejection points. Having one place that knows "after quota
is reserved, post the message; if posting fails, release quota then delete the
file" is far easier to reason about, test, and change than weaving that logic
across four independent services.

**What choreography would make harder.** With choreography each service reacts
to the previous event, so the order of operations is an emergent property of who
subscribes to what. One missed or duplicated subscription silently breaks the
flow, debugging a stuck saga means reconstructing the chain across four services,
and adding a step (e.g. an antivirus scan) means editing several services instead
of one orchestrator.

**Where the state lives.** In the orchestrator's `ISagaStateRepository`. Only the
orchestrator reads or writes saga state — the services stay stateless — which
keeps the coordination concern in a single place.

## What the demo proves

`dotnet run` in `apps/saga/` exercises three scenarios against the in-memory bus:

1. **Happy path** — 500 KB file, 1 MB quota → all four steps succeed, saga
   `COMPLETED`.
2. **Quota exceeded** (step 2 fails) — 2 MB file → `DeleteTempFile`, files
   stored back to 0, nothing charged, nothing posted.
3. **Deeper failure** (step 3 fails) — message post fails → compensating
   `ReleaseQuota` then `DeleteTempFile`, run in reverse, leaving quota at 0 and
   no temp file.

## Limitations / open questions

- **A message that reached users cannot be un-posted.** `DeleteMessage` removes
  the row, but recipients who already saw it keep their copy. Compensation here
  means "remove it from the channel", not "unhappen it".
- **Channel activity cannot be perfectly reverted.** A better compensation than
  none is to restore the previous timestamp (`RevertChannelActivity` is defined
  but unused in this cut) — it is best-effort.
- **The in-memory bus is synchronous** for demonstration. On RabbitMQ the steps
  are asynchronous, so the state must be persisted and the saga must tolerate
  duplicate/late messages (idempotency per step).
