using Saga.Bus;
using Saga.Contracts;
using Saga.Services;
using Saga.State;

namespace Saga.Saga;

// ORCHESTRATION: this one class owns the whole flow. It receives every command
// and event that belongs to the file-attachment saga and decides the next step
// (or the compensation) from the persisted state. All the "what happens next"
// logic lives in one place — the services only do their local work and report.
public sealed class FileAttachmentSaga
{
    private const string SubscriptionId = "file-attachment-saga";

    private readonly IMessageClient _bus;
    private readonly ISagaStateRepository _repo;
    private readonly SagaLog _log;

    public FileAttachmentSaga(IMessageClient bus, ISagaStateRepository repo, SagaLog log)
    {
        _bus = bus;
        _repo = repo;
        _log = log;
    }

    public async Task StartAsync()
    {
        await _bus.SubscribeAsync<InitiateFileAttachment>(SubscriptionId, HandleInitiateAsync);
        await _bus.SubscribeAsync<FileStored>(SubscriptionId, HandleFileStoredAsync);
        await _bus.SubscribeAsync<FileStoreFailed>(SubscriptionId, HandleFileStoreFailedAsync);
        await _bus.SubscribeAsync<QuotaReserved>(SubscriptionId, HandleQuotaReservedAsync);
        await _bus.SubscribeAsync<QuotaExceeded>(SubscriptionId, HandleQuotaExceededAsync);
        await _bus.SubscribeAsync<MessagePosted>(SubscriptionId, HandleMessagePostedAsync);
        await _bus.SubscribeAsync<MessagePostFailed>(SubscriptionId, HandleMessagePostFailedAsync);
        await _bus.SubscribeAsync<ChannelActivityUpdated>(SubscriptionId, HandleChannelActivityUpdatedAsync);
        await _bus.SubscribeAsync<ChannelActivityUpdateFailed>(SubscriptionId, HandleChannelActivityUpdateFailedAsync);
    }

    // ---- Step 1: store the temp file ---------------------------------------
    private async Task HandleInitiateAsync(InitiateFileAttachment message)
    {
        var state = new FileAttachmentSagaState
        {
            SagaId = message.SagaId,
            UserId = message.UserId,
            ChannelId = message.ChannelId,
            FileName = message.FileName,
            FileSizeBytes = message.FileSizeBytes
        };
        await _repo.Save(state);
        _log.Step(message.SagaId, "initiate", $"start saga for '{message.FileName}' ({message.FileSizeBytes:N0} bytes)");

        await _bus.PublishAsync(new StoreTempFile(message.SagaId, message.UserId, message.FileName, message.FileSizeBytes));
    }

    private async Task HandleFileStoredAsync(FileStored message)
    {
        var state = await _repo.GetById(message.SagaId);
        if (state is null) return;

        state.FileStored = true;
        state.FileUrl = message.FileUrl;
        await _repo.Save(state);
        _log.Step(message.SagaId, "step 1 ok", $"temp file stored at {message.FileUrl}");

        // Step 2: reserve quota.
        await _bus.PublishAsync(new ReserveQuota(state.SagaId, state.UserId, state.FileSizeBytes));
    }

    private async Task HandleFileStoreFailedAsync(FileStoreFailed message)
    {
        var state = await _repo.GetById(message.SagaId);
        if (state is null) return;

        await FailAsync(state, message.Reason, "nothing to compensate yet");
    }

    // ---- Step 2: reserve quota ---------------------------------------------
    private async Task HandleQuotaReservedAsync(QuotaReserved message)
    {
        var state = await _repo.GetById(message.SagaId);
        if (state is null) return;

        state.QuotaReserved = true;
        await _repo.Save(state);
        _log.Step(message.SagaId, "step 2 ok", "quota reserved");

        // Step 3: post the message with the attachment.
        await _bus.PublishAsync(new PostMessageWithAttachment(
            state.SagaId, state.UserId, state.ChannelId, state.FileName, state.FileUrl!));
    }

    private async Task HandleQuotaExceededAsync(QuotaExceeded message)
    {
        var state = await _repo.GetById(message.SagaId);
        if (state is null) return;

        state.IsFailed = true;
        state.FailureReason = message.Reason;

        // Compensate step 1: the temp file must go.
        await _bus.PublishAsync(new DeleteTempFile(state.SagaId, state.FileName));
        state.CompensationsRun.Add("DeleteTempFile");
        _log.Step(message.SagaId, "compensate", "QuotaExceeded -> DeleteTempFile");

        state.CompletedAt = DateTime.UtcNow;
        await _repo.Save(state);
    }

    // ---- Step 3: post the message ------------------------------------------
    private async Task HandleMessagePostedAsync(MessagePosted message)
    {
        var state = await _repo.GetById(message.SagaId);
        if (state is null) return;

        state.MessagePosted = true;
        state.MessageId = message.MessageId;
        await _repo.Save(state);
        _log.Step(message.SagaId, "step 3 ok", $"message {message.MessageId} posted");

        // Step 4: update channel activity.
        await _bus.PublishAsync(new UpdateChannelActivity(state.SagaId, state.ChannelId));
    }

    private async Task HandleMessagePostFailedAsync(MessagePostFailed message)
    {
        var state = await _repo.GetById(message.SagaId);
        if (state is null) return;

        state.IsFailed = true;
        state.FailureReason = message.Reason;

        // Compensate in reverse: quota (step 2) then temp file (step 1).
        if (state.QuotaReserved)
        {
            await _bus.PublishAsync(new ReleaseQuota(state.SagaId, state.UserId, state.FileSizeBytes));
            state.CompensationsRun.Add("ReleaseQuota");
        }
        if (state.FileStored)
        {
            await _bus.PublishAsync(new DeleteTempFile(state.SagaId, state.FileName));
            state.CompensationsRun.Add("DeleteTempFile");
        }
        _log.Step(message.SagaId, "compensate",
            $"MessagePostFailed -> {string.Join(" + ", state.CompensationsRun)}");

        state.CompletedAt = DateTime.UtcNow;
        await _repo.Save(state);
    }

    // ---- Step 4: update channel activity (saga completes here) --------------
    private async Task HandleChannelActivityUpdatedAsync(ChannelActivityUpdated message)
    {
        var state = await _repo.GetById(message.SagaId);
        if (state is null) return;

        state.IsCompleted = true;
        state.CompletedAt = DateTime.UtcNow;
        await _repo.Save(state);
        _log.Step(message.SagaId, "complete", "all steps succeeded");
    }

    private async Task HandleChannelActivityUpdateFailedAsync(ChannelActivityUpdateFailed message)
    {
        var state = await _repo.GetById(message.SagaId);
        if (state is null) return;

        state.IsFailed = true;
        state.FailureReason = message.Reason;

        // Compensate in reverse: step 3 (message), step 2 (quota), step 1 (file).
        if (state.MessagePosted && state.MessageId is not null)
        {
            await _bus.PublishAsync(new DeleteMessage(state.SagaId, state.MessageId.Value));
            state.CompensationsRun.Add("DeleteMessage");
        }
        if (state.QuotaReserved)
        {
            await _bus.PublishAsync(new ReleaseQuota(state.SagaId, state.UserId, state.FileSizeBytes));
            state.CompensationsRun.Add("ReleaseQuota");
        }
        if (state.FileStored)
        {
            await _bus.PublishAsync(new DeleteTempFile(state.SagaId, state.FileName));
            state.CompensationsRun.Add("DeleteTempFile");
        }
        _log.Step(message.SagaId, "compensate",
            $"ChannelActivityUpdateFailed -> {string.Join(" + ", state.CompensationsRun)}");

        state.CompletedAt = DateTime.UtcNow;
        await _repo.Save(state);
    }

    private async Task FailAsync(FileAttachmentSagaState state, string reason, string note)
    {
        state.IsFailed = true;
        state.FailureReason = reason;
        state.CompletedAt = DateTime.UtcNow;
        await _repo.Save(state);
        _log.Step(state.SagaId, "failed", $"{reason} ({note})");
    }
}
