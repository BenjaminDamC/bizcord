using Saga.Bus;
using Saga.Contracts;
using Saga.Saga;
using Saga.Services;
using Saga.State;

// Each scenario runs against a fresh set of stores, so the counts in the output
// describe one saga in isolation.

async Task<Result> RunScenarioAsync(string fileName, long sizeBytes, long quotaLimitBytes, bool failPost = false)
{
    var bus = new InMemoryMessageClient();
    var log = new SagaLog();
    var repo = new InMemorySagaStateRepository();
    var files = new FileStore();
    var quota = new QuotaStore(quotaLimitBytes);
    var messages = new MessageStore { FailNextPost = failPost };
    var channels = new ChannelStore();

    await new FileService(bus, files).StartAsync();
    await new QuotaService(bus, quota).StartAsync();
    await new MessageService(bus, messages).StartAsync();
    await new ChannelService(bus, channels).StartAsync();
    await new FileAttachmentSaga(bus, repo, log).StartAsync();

    var userId = Guid.NewGuid();
    var sagaId = Guid.NewGuid();
    await bus.PublishAsync(new InitiateFileAttachment(sagaId, userId, Guid.NewGuid(), fileName, sizeBytes));

    var state = (await repo.GetById(sagaId))!;
    return new Result(state, files.TempCount, quota.Used(userId), messages.Count);
}

// ---------------------------------------------------------------------------
// 1. Happy path: a 500 KB file fits inside the 1 MB quota. All four steps run
//    and the saga completes.
// ---------------------------------------------------------------------------
Console.WriteLine("\n=== HAPPY PATH — 500 KB file, 1 MB quota ===");
var happy = await RunScenarioAsync("report.pdf", 500_000, 1_000_000);
Console.WriteLine($"  --> completed={happy.State.IsCompleted} failed={happy.State.IsFailed} " +
                  $"steps: file={happy.State.FileStored} quota={happy.State.QuotaReserved} message={happy.State.MessagePosted}");
Console.WriteLine($"  --> filesStored={happy.TempFiles} quotaUsed={happy.QuotaUsed:N0} messages={happy.Messages}");

// ---------------------------------------------------------------------------
// 2. Failure path: a 2 MB file exceeds the 1 MB quota at step 2, so the saga
//    compensates step 1 (the temp file) and stops. Nothing is charged or posted.
// ---------------------------------------------------------------------------
Console.WriteLine("\n=== FAILURE PATH — 2 MB file, 1 MB quota (QuotaExceeded at step 2) ===");
var fail = await RunScenarioAsync("huge.zip", 2_000_000, 1_000_000);
Console.WriteLine($"  --> completed={fail.State.IsCompleted} failed={fail.State.IsFailed}");
Console.WriteLine($"  --> reason: {fail.State.FailureReason}");
Console.WriteLine($"  --> compensations: {string.Join(", ", fail.State.CompensationsRun)}");
Console.WriteLine($"  --> filesStored={fail.TempFiles} (0 = temp file deleted) " +
                  $"quotaUsed={fail.QuotaUsed:N0} (0 = nothing charged) messages={fail.Messages} (0 = nothing posted)");

// ---------------------------------------------------------------------------
// 3. Deeper failure: the message post (step 3) fails, so the saga must unwind
//    step 2 (release quota) and step 1 (delete the temp file) — in reverse.
// ---------------------------------------------------------------------------
Console.WriteLine("\n=== DEEP FAILURE — 500 KB file, message post fails at step 3 ===");
var deep = await RunScenarioAsync("report.pdf", 500_000, 1_000_000, failPost: true);
Console.WriteLine($"  --> completed={deep.State.IsCompleted} failed={deep.State.IsFailed}");
Console.WriteLine($"  --> reason: {deep.State.FailureReason}");
Console.WriteLine($"  --> compensations: {string.Join(", ", deep.State.CompensationsRun)}");
Console.WriteLine($"  --> filesStored={deep.TempFiles} (0 = temp deleted) " +
                  $"quotaUsed={deep.QuotaUsed:N0} (0 = quota released) messages={deep.Messages} (0 = never posted)");

Console.WriteLine("\n=== SUMMARY ===");
Console.WriteLine($"  happy saga   : {(happy.State.IsCompleted ? "COMPLETED" : "FAILED")}");
Console.WriteLine($"  quota-fail   : {(fail.State.IsFailed ? "COMPENSATED" : "UNEXPECTED")} -> {string.Join(", ", fail.State.CompensationsRun)}");
Console.WriteLine($"  message-fail : {(deep.State.IsFailed ? "COMPENSATED" : "UNEXPECTED")} -> {string.Join(", ", deep.State.CompensationsRun)}");

internal sealed record Result(FileAttachmentSagaState State, int TempFiles, long QuotaUsed, int Messages);
