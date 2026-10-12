using LiveTranslate.Core;
using NAudio.CoreAudioApi;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace LiveTranslate.Audio;

/// <summary>
/// Bắt âm thanh, đổi về PCM 16-bit mono 16 kHz. Hai chế độ: loopback — bắt mọi thứ đang render
/// ra một endpoint PHÁT (chiều nghe); hoặc thu thẳng từ một endpoint THU như mic thật (chiều nói).
/// </summary>
/// <remarks>
/// Một lớp cho cả hai vì mọi thứ sau thiết bị y hệt nhau: <see cref="WasapiLoopbackCapture"/> là
/// lớp con của <see cref="WasapiCapture"/>, và hai bẫy <c>ReadFully</c>/MediaFoundation bên dưới
/// đúng ở mic thật y như ở loopback.
/// </remarks>
public sealed class CaptureSource : IAudioChunkSource
{
    /// <summary>
    /// 10 giây. Đo được: hở khi xoay phiên là 0,83s, nên đây là biên 12 lần. Trong lúc hở,
    /// capture vẫn bơm vào buffer này còn <c>WirePacer</c> vẫn cộng ngân sách — nhờ vậy phần
    /// tồn đọng được gửi nốt thay vì mất tiếng.
    /// </summary>
    private const int BufferSeconds = 10;

    private readonly MMDevice _device;
    private readonly WasapiCapture _capture;
    private readonly BufferedWaveProvider _buffer;
    private readonly MediaFoundationResampler _resampler;
    private volatile Exception? _fault;
    private bool _disposed;

    /// <param name="loopback">true: <paramref name="device"/> là endpoint PHÁT, bắt loopback.
    /// false: <paramref name="device"/> là endpoint THU (mic).</param>
    public CaptureSource(MMDevice device, bool loopback)
    {
        _device = device;

        // Resampler là thành phần Media Foundation; phải khởi động subsystem trước khi tạo.
        // Gọi nhiều lần an toàn — API này đếm tham chiếu.
        MediaFoundationApi.Startup();

        _capture = loopback ? new WasapiLoopbackCapture(device) : new WasapiCapture(device);

        // ReadFully = true là CÓ Ý: MediaFoundationTransform đóng băng vĩnh viễn ở trạng thái
        // end-of-stream ngay khi nguồn trả 0 byte một lần. Đệm silence để nó không bao giờ
        // thấy 0. Hệ quả: buffer này KHÔNG chặn nhịp được — việc đó là của WirePacer.
        _buffer = new BufferedWaveProvider(_capture.WaveFormat)
        {
            ReadFully = true,
            DiscardOnBufferOverflow = true,
            BufferDuration = TimeSpan.FromSeconds(BufferSeconds),
        };

        _capture.DataAvailable += (_, e) => _buffer.AddSamples(e.Buffer, 0, e.BytesRecorded);

        // NAudio báo thiết bị chết qua đây chứ không ném ra chỗ đang đọc. Không bắt lấy thì
        // capture dừng lặng lẽ, còn Read vẫn trả đủ 3200 byte silence mãi mãi vì ReadFully.
        _capture.RecordingStopped += (_, e) => { if (e.Exception is not null) _fault = e.Exception; };

        _resampler = new MediaFoundationResampler(_buffer, new WaveFormat(LiveMessages.WireRate, 16, 1))
        {
            ResamplerQuality = 60,
        };
    }

    public string DeviceName => _device.FriendlyName;

    public Exception? Fault => _fault;

    public void Start() => _capture.StartRecording();

    public void Stop()
    {
        // TranslationRun.Stop() hết hạn chờ 5 giây thì dispose trước, rồi finally của engine mới gọi
        // Stop(). NAudio chịu được, nhưng nói thẳng ý định ở đây rẻ hơn là để người sau đi tra.
        if (_disposed) return;
        _capture.StopRecording();
    }

    public int Read(byte[] chunk) => _resampler.Read(chunk, 0, chunk.Length);

    // An toàn khi capture đang ghi song song: CircularBuffer của NAudio tự khoá.
    public void DiscardBacklog() => _buffer.ClearBuffer();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Thứ tự ngoài vào trong: resampler giữ tham chiếu tới buffer, capture giữ thiết bị.
        try { _capture.StopRecording(); } catch (Exception) { /* đã dừng rồi */ }
        _resampler.Dispose();
        _capture.Dispose();
        _device.Dispose();
    }
}
