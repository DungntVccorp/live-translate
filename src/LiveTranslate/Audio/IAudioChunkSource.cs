namespace LiveTranslate.Audio;

/// <summary>
/// Nguồn PCM 16-bit mono 16 kHz cho đường gửi lên API.
/// </summary>
/// <remarks>
/// Tồn tại để <c>TranslateEngine</c> không bao giờ nhìn thấy tên thiết bị hay
/// <c>WasapiLoopbackCapture</c>. Chiều dịch ngược sau này chỉ cần một hiện thực khác đọc từ
/// micro thật — xem spec §3.7 và §10.
/// </remarks>
public interface IAudioChunkSource : IDisposable
{
    string DeviceName { get; }

    void Start();

    void Stop();

    /// <summary>Đọc tối đa <c>chunk.Length</c> byte. Trả về số byte thực sự đọc được.</summary>
    /// <remarks>
    /// Trả 0 nghĩa là "chưa có gì để đọc lúc này", KHÔNG phải "hết luồng" — người gọi phải chờ
    /// rồi hỏi lại. Hiện thực loopback hiện tại không bao giờ trả 0 (resampler đọc đầy bằng
    /// silence), nhưng hiện thực micro thật cho chiều dịch ngược thì có.
    /// </remarks>
    int Read(byte[] chunk);

    /// <summary>Thiết bị đã chết giữa chừng, hoặc null nếu vẫn khoẻ.</summary>
    /// <remarks>
    /// Rút tai nghe, tắt driver, hay khởi động lại thiết bị đều làm WASAPI trả
    /// <c>AUDCLNT_E_DEVICE_INVALIDATED</c>. NAudio báo việc đó qua sự kiện dừng chứ không ném
    /// ra chỗ đang đọc/ghi, nên nếu không lộ ra đây thì app cứ chạy tiếp như không có gì.
    /// </remarks>
    Exception? Fault { get; }
}
