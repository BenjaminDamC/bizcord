using Saga.Bus;
using Saga.Contracts;

namespace Saga.Services;

// ---------------------------------------------------------------------------
// The stores are the "databases" each service owns. In production each would be
// a separate service with its own storage; here they are in-memory so the saga
// can be exercised without external dependencies.
// ---------------------------------------------------------------------------

public sealed class FileStore
{
    private readonly Dictionary<string, long> _temp = new();
    public string StoreTemp(string fileName, long size)
    {
        _temp[fileName] = size;
        return $"https://files.bizcord.local/{fileName}";
    }
    public void DeleteTemp(string fileName) => _temp.Remove(fileName);
    public int TempCount => _temp.Count;
}

public sealed class QuotaStore
{
    private readonly long _limit;
    private readonly Dictionary<Guid, long> _used = new();

    public QuotaStore(long limitBytes) => _limit = limitBytes;

    public bool TryReserve(Guid userId, long bytes, out string reason)
    {
        var used = _used.GetValueOrDefault(userId);
        if (used + bytes > _limit)
        {
            reason = $"quota exceeded: would use {used + bytes:N0} of {_limit:N0} bytes";
            return false;
        }
        _used[userId] = used + bytes;
        reason = "";
        return true;
    }

    public void Release(Guid userId, long bytes)
        => _used[userId] = Math.Max(0, _used.GetValueOrDefault(userId) - bytes);

    public long Used(Guid userId) => _used.GetValueOrDefault(userId);
}

public sealed class MessageStore
{
    private readonly Dictionary<Guid, string> _messages = new();
    public bool FailNextPost { get; set; }
    public Guid Post(string content)
    {
        var id = Guid.NewGuid();
        _messages[id] = content;
        return id;
    }
    public void Delete(Guid id) => _messages.Remove(id);
    public int Count => _messages.Count;
}

public sealed class ChannelStore
{
    private readonly Dictionary<Guid, DateTime> _activity = new();
    public void Touch(Guid channelId) => _activity[channelId] = DateTime.UtcNow;
    public DateTime? Activity(Guid channelId) => _activity.TryGetValue(channelId, out var t) ? t : null;
}

// ---------------------------------------------------------------------------
// The four (simulated) services. Each one only does its local work and reports
// what happened — it has no idea it is part of a saga. They subscribe to their
// own commands over the message client, exactly as real services would.
// ---------------------------------------------------------------------------

public sealed class FileService
{
    private readonly IMessageClient _bus;
    private readonly FileStore _store;

    public FileService(IMessageClient bus, FileStore store) { _bus = bus; _store = store; }

    public async Task StartAsync()
    {
        await _bus.SubscribeAsync<StoreTempFile>("file", async message =>
        {
            var url = _store.StoreTemp(message.FileName, message.FileSizeBytes);
            await _bus.PublishAsync(new FileStored(message.SagaId, url));
        });

        await _bus.SubscribeAsync<DeleteTempFile>("file", message =>
        {
            _store.DeleteTemp(message.FileName);
            return Task.CompletedTask;
        });
    }
}

public sealed class QuotaService
{
    private readonly IMessageClient _bus;
    private readonly QuotaStore _store;

    public QuotaService(IMessageClient bus, QuotaStore store) { _bus = bus; _store = store; }

    public async Task StartAsync()
    {
        await _bus.SubscribeAsync<ReserveQuota>("quota", async message =>
        {
            if (_store.TryReserve(message.UserId, message.FileSizeBytes, out var reason))
                await _bus.PublishAsync(new QuotaReserved(message.SagaId));
            else
                await _bus.PublishAsync(new QuotaExceeded(message.SagaId, reason));
        });

        await _bus.SubscribeAsync<ReleaseQuota>("quota", message =>
        {
            _store.Release(message.UserId, message.FileSizeBytes);
            return Task.CompletedTask;
        });
    }
}

public sealed class MessageService
{
    private readonly IMessageClient _bus;
    private readonly MessageStore _store;

    public MessageService(IMessageClient bus, MessageStore store) { _bus = bus; _store = store; }

    public async Task StartAsync()
    {
        await _bus.SubscribeAsync<PostMessageWithAttachment>("message", async message =>
        {
            if (_store.FailNextPost)
            {
                _store.FailNextPost = false;
                await _bus.PublishAsync(new MessagePostFailed(message.SagaId, "simulated storage error"));
                return;
            }
            var id = _store.Post($"[file:{message.FileName}] {message.FileUrl}");
            await _bus.PublishAsync(new MessagePosted(message.SagaId, id));
        });

        await _bus.SubscribeAsync<DeleteMessage>("message", message =>
        {
            _store.Delete(message.MessageId);
            return Task.CompletedTask;
        });
    }
}

public sealed class ChannelService
{
    private readonly IMessageClient _bus;
    private readonly ChannelStore _store;

    public ChannelService(IMessageClient bus, ChannelStore store) { _bus = bus; _store = store; }

    public async Task StartAsync()
    {
        await _bus.SubscribeAsync<UpdateChannelActivity>("channel", async message =>
        {
            _store.Touch(message.ChannelId);
            await _bus.PublishAsync(new ChannelActivityUpdated(message.SagaId));
        });
    }
}
