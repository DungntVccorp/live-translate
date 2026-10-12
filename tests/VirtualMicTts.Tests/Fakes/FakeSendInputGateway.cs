using VirtualMicTts.Input;

namespace VirtualMicTts.Tests.Fakes;

public sealed class FakeSendInputGateway : ISendInputGateway
{
    private readonly int? _acceptOnly;

    /// <param name="acceptOnly">Số sự kiện Windows "nhận"; null = nhận hết.</param>
    public FakeSendInputGateway(int? acceptOnly = null) => _acceptOnly = acceptOnly;

    public List<InputEvent[]> Batches { get; } = new();

    public uint Send(InputEvent[] events)
    {
        Batches.Add(events);
        return (uint)(_acceptOnly ?? events.Length);
    }
}
