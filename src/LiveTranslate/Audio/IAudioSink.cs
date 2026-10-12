namespace LiveTranslate.Audio;

/// <summary>Đích nhận PCM 16-bit mono 24 kHz mà API trả về.</summary>
public interface IAudioSink : IDisposable
{
    string DeviceName { get; }

    void Start();

    void Stop();

    void Write(byte[] pcm24k);

    /// <summary>Thiết bị đã chết giữa chừng, hoặc null nếu vẫn khoẻ.</summary>
    /// <remarks>
    /// Rút tai nghe, tắt driver, hay khởi động lại thiết bị đều làm WASAPI trả
    /// <c>AUDCLNT_E_DEVICE_INVALIDATED</c>. NAudio báo việc đó qua sự kiện dừng chứ không ném
    /// ra chỗ đang đọc/ghi, nên nếu không lộ ra đây thì app cứ chạy tiếp như không có gì.
    /// </remarks>
    Exception? Fault { get; }
}
