namespace LiveTranslate.Audio;

/// <summary>
/// Nguồn PCM 16-bit mono 16 kHz cho đường gửi lên API.
/// </summary>
/// <remarks>
/// Tồn tại để <c>TranslateEngine</c> không bao giờ nhìn thấy tên thiết bị hay
/// <c>WasapiCapture</c>. Cả hai chiều dùng chung <c>CaptureSource</c>: chiều nghe bắt loopback,
/// chiều nói thu mic thật.
/// </remarks>
public interface IAudioChunkSource : IDisposable
{
    string DeviceName { get; }

    void Start();

    void Stop();

    /// <summary>Đọc tối đa <c>chunk.Length</c> byte. Trả về số byte thực sự đọc được.</summary>
    /// <remarks>
    /// Trả 0 nghĩa là "chưa có gì để đọc lúc này", KHÔNG phải "hết luồng" — người gọi phải chờ
    /// rồi hỏi lại. <c>CaptureSource</c> không bao giờ trả 0 (resampler đọc đầy bằng silence), ở
    /// cả loopback lẫn mic thật; hợp đồng vẫn giữ để hiện thực khác không bị ràng buộc.
    /// </remarks>
    int Read(byte[] chunk);

    /// <summary>Bỏ mọi tiếng đã thu mà chưa đọc.</summary>
    /// <remarks>
    /// Chiều nói gọi khi không giữ phím. Sau một khoảng hở dài hơn 2 giây (nối lại phiên),
    /// <c>WirePacer</c> chỉ cho bù 2 giây, phần dư nằm lại trong buffer và đọc 1:1 mãi về sau. Khi đó
    /// quyết định phím bị so với tiếng của mấy giây trước: nhấn phím gửi đi câu nói TRƯỚC khi nhấn.
    /// </remarks>
    void DiscardBacklog();

    /// <summary>Thiết bị đã chết giữa chừng, hoặc null nếu vẫn khoẻ.</summary>
    /// <remarks>
    /// Rút tai nghe, tắt driver, hay khởi động lại thiết bị đều làm WASAPI trả
    /// <c>AUDCLNT_E_DEVICE_INVALIDATED</c>. NAudio báo việc đó qua sự kiện dừng chứ không ném
    /// ra chỗ đang đọc/ghi, nên nếu không lộ ra đây thì app cứ chạy tiếp như không có gì.
    /// </remarks>
    Exception? Fault { get; }
}
