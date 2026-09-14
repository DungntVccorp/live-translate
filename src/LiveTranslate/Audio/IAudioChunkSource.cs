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
    int Read(byte[] chunk);
}
