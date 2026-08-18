namespace VirtualMicTts.Input;

public interface IHotkeyListener : IDisposable
{
    event EventHandler? Triggered;

    /// <summary>
    /// True nếu hiện có một tổ hợp phím đang được đăng ký với Windows. False sau một lần
    /// <see cref="Register"/> thất bại hoặc sau <see cref="Unregister"/> — dùng để phát hiện
    /// tình trạng "không có phím tắt nào đang hoạt động" mà không cần theo dõi riêng.
    /// </summary>
    bool IsRegistered { get; }

    /// <returns>false nếu tổ hợp phím đã bị ứng dụng khác chiếm.</returns>
    bool Register(KeyCombo combo);

    void Unregister();
}
