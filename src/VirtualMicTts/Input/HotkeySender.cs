namespace VirtualMicTts.Input;

public sealed class HotkeySender : IHotkeySender
{
    /// <summary>Scancode của cả hai phím Alt. Cờ ExtendedKey là thứ phân biệt phải với trái.</summary>
    private const ushort AltScanCode = 0x38;

    private readonly ISendInputGateway _gateway;

    public HotkeySender(ISendInputGateway gateway) => _gateway = gateway;

    public event EventHandler<string>? Blocked;

    public void Press(KeyCombo combo)
    {
        var events = BuildEvents(combo);
        var accepted = _gateway.Send(events);

        if (accepted < events.Length)
        {
            Blocked?.Invoke(this,
                $"Windows chỉ nhận {accepted}/{events.Length} sự kiện phím. Ứng dụng đích có thể " +
                "đang chạy với quyền cao hơn — hãy mở VirtualMicTts bằng quyền Administrator.");
        }
    }

    public static InputEvent[] BuildEvents(KeyCombo combo)
    {
        var modifiers = ModifierKeys(combo.Modifiers);
        var events = new List<InputEvent>(modifiers.Count * 2 + 2);

        foreach (var modifier in modifiers) events.Add(Down(modifier));
        events.Add(Down(combo.Key));
        events.Add(Up(combo.Key));
        for (var i = modifiers.Count - 1; i >= 0; i--) events.Add(Up(modifiers[i]));

        return events.ToArray();
    }

    private static List<VirtualKey> ModifierKeys(KeyModifiers modifiers)
    {
        var keys = new List<VirtualKey>(4);
        if (modifiers.HasFlag(KeyModifiers.Ctrl)) keys.Add(VirtualKey.LeftCtrl);
        if (modifiers.HasFlag(KeyModifiers.Shift)) keys.Add(VirtualKey.LeftShift);
        if (modifiers.HasFlag(KeyModifiers.Alt)) keys.Add(VirtualKey.LeftAlt);
        if (modifiers.HasFlag(KeyModifiers.Win)) keys.Add(VirtualKey.LeftWin);
        return keys;
    }

    private static InputEvent Down(VirtualKey key) => key == VirtualKey.RightAlt
        ? new InputEvent(AltScanCode, 0, InputEventFlags.ScanCode | InputEventFlags.ExtendedKey)
        : new InputEvent(0, (ushort)key, InputEventFlags.KeyDown);

    private static InputEvent Up(VirtualKey key) => key == VirtualKey.RightAlt
        ? new InputEvent(AltScanCode, 0,
            InputEventFlags.ScanCode | InputEventFlags.ExtendedKey | InputEventFlags.KeyUp)
        : new InputEvent(0, (ushort)key, InputEventFlags.KeyUp);
}
