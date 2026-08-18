namespace VirtualMicTts.Input;

public interface IHotkeyListener : IDisposable
{
    event EventHandler? Triggered;

    /// <returns>false nếu tổ hợp phím đã bị ứng dụng khác chiếm.</returns>
    bool Register(KeyCombo combo);

    void Unregister();
}
