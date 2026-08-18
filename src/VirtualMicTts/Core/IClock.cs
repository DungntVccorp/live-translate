namespace VirtualMicTts.Core;

public interface IClock
{
    Task DelayAsync(int milliseconds, CancellationToken ct);
}
