namespace Saga.State;

// The saga's memory. Handlers are stateless — they load this, act, and save it.
// Each saga instance is identified by its SagaId and persists between messages.
public sealed class FileAttachmentSagaState
{
    public Guid SagaId { get; set; }
    public Guid UserId { get; set; }
    public Guid ChannelId { get; set; }
    public string FileName { get; set; } = "";
    public long FileSizeBytes { get; set; }

    public string? FileUrl { get; set; }
    public Guid? MessageId { get; set; }

    public bool FileStored { get; set; }
    public bool QuotaReserved { get; set; }
    public bool MessagePosted { get; set; }

    public bool IsCompleted { get; set; }
    public bool IsFailed { get; set; }
    public string? FailureReason { get; set; }

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public List<string> CompensationsRun { get; } = new();
}

public interface ISagaStateRepository
{
    Task<FileAttachmentSagaState?> GetById(Guid sagaId);
    Task Save(FileAttachmentSagaState state);
}

public sealed class InMemorySagaStateRepository : ISagaStateRepository
{
    private readonly Dictionary<Guid, FileAttachmentSagaState> _states = new();

    public Task<FileAttachmentSagaState?> GetById(Guid sagaId)
        => Task.FromResult(_states.TryGetValue(sagaId, out var state) ? state : null);

    public Task Save(FileAttachmentSagaState state)
    {
        _states[state.SagaId] = state;
        return Task.CompletedTask;
    }
}
