namespace Saga.Services;

public sealed class SagaLog
{
    public void Header(string title) => Console.WriteLine($"\n=== {title} ===");
    public void Line(string text) => Console.WriteLine(text);

    public void Step(Guid sagaId, string label, string detail)
        => Console.WriteLine($"  [{sagaId.ToString()[..8]}] {label,-12} {detail}");
}
