namespace VirtualMicTts.Core;

public sealed class SystemClock : IClock
{
    public Task DelayAsync(int milliseconds, CancellationToken ct) =>
        milliseconds <= 0 ? Task.CompletedTask : Task.Delay(milliseconds, ct);
}
