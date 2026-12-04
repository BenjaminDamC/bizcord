namespace Saga.Contracts;

// ---------------------------------------------------------------------------
// Saga: "A user sends a file that turns out to be too large" (W46 scenario 2).
//
// Every transition in the saga is a message. Every message carries the SagaId
// so the stateless handlers can correlate it back to one saga instance.
// Commands tell a service to do something; events report what happened.
// ---------------------------------------------------------------------------

// ---- Commands (tell a service to act) -------------------------------------

public record InitiateFileAttachment(
    Guid SagaId, Guid UserId, Guid ChannelId, string FileName, long FileSizeBytes);

public record StoreTempFile(Guid SagaId, Guid UserId, string FileName, long FileSizeBytes);
public record DeleteTempFile(Guid SagaId, string FileName);

public record ReserveQuota(Guid SagaId, Guid UserId, long FileSizeBytes);
public record ReleaseQuota(Guid SagaId, Guid UserId, long FileSizeBytes);

public record PostMessageWithAttachment(
    Guid SagaId, Guid UserId, Guid ChannelId, string FileName, string FileUrl);
public record DeleteMessage(Guid SagaId, Guid MessageId);

public record UpdateChannelActivity(Guid SagaId, Guid ChannelId);
public record RevertChannelActivity(Guid SagaId, Guid ChannelId);

// ---- Events (something happened) ------------------------------------------

public record FileStored(Guid SagaId, string FileUrl);
public record FileStoreFailed(Guid SagaId, string Reason);

public record QuotaReserved(Guid SagaId);
public record QuotaExceeded(Guid SagaId, string Reason);

public record MessagePosted(Guid SagaId, Guid MessageId);
public record MessagePostFailed(Guid SagaId, string Reason);

public record ChannelActivityUpdated(Guid SagaId);
public record ChannelActivityUpdateFailed(Guid SagaId, string Reason);
