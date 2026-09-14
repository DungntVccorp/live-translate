using LiveTranslate.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using VirtualMicTts.Audio;

namespace LiveTranslate.Audio;

/// <summary>
/// Một <see cref="WasapiOut"/> sống suốt buổi, được bơm liên tục bằng PCM 24 kHz từ API.
/// </summary>
/// <remarks>
/// Khác hẳn <c>AudioRouter</c> của app TTS, thứ phát trọn một mảng byte rồi kết thúc. Ở đây
/// audio về là một dòng chảy không có điểm cuối: đo được model stream liên tục 96,8% đồng hồ
/// thực suốt phiên, kể cả khi client không gửi gì.
/// </remarks>
public sealed class TranslateStreamPlayer : IAudioSink
{
    /// <summary>30 giây tồn đọng tối đa. Quá thì bỏ mẫu cũ — thà mất tiếng còn hơn trễ dồn.</summary>
    private const int BufferSeconds = 30;

    private const int LatencyMs = 100;

    private readonly MMDevice _device;
    private readonly BufferedWaveProvider _buffer;
    private readonly WasapiOut _player;
    private readonly IWaveProvider _adapted;
    private volatile Exception? _fault;
    private bool _disposed;

    public TranslateStreamPlayer(MMDevice device)
    {
        _device = device;

        _buffer = new BufferedWaveProvider(new WaveFormat(LiveMessages.BackRate, 16, 1))
        {
            // Tường minh chứ không dựa vào mặc định của thư viện: ReadFully = false thì khoảng
            // hở 0,83 giây lúc xoay phiên sẽ kết thúc luồng và người dùng mất tiếng cả buổi còn
            // lại. Mặc định hiện tại đúng là true, nhưng đó là chi tiết của NAudio chứ không
            // phải lời hứa với ta.
            ReadFully = true,
            DiscardOnBufferOverflow = true,
            BufferDuration = TimeSpan.FromSeconds(BufferSeconds),
        };

        // Đọc MixFormat một lần rồi dispose AudioClient: mỗi lần chạm property AudioClient mở
        // một tham chiếu COM mới mà không bao giờ giải phóng. Cùng lý do như WasapiDeviceCatalog.
        var client = _device.AudioClient;
        var mix = client.MixFormat;
        client.Dispose();

        // Adapter trả về CHÍNH provider khi định dạng đã khớp, và một wrapper mới khi không.
        // Ở đây gần như luôn không khớp (24 kHz mono so với 48 kHz stereo float).
        _adapted = new MediaFoundationWaveFormatAdapter().Adapt(_buffer, mix);

        _player = new WasapiOut(_device, AudioClientShareMode.Shared, useEventSync: false, LatencyMs);

        // Rút tai nghe giữa cuộc họp thì WasapiOut ăn AUDCLNT_E_DEVICE_INVALIDATED và chết ở
        // đây, không ném ra chỗ đang Write. Không bắt lấy thì Write cứ nhét vào một buffer
        // không bao giờ được rút ra, engine vẫn gửi audio lên và vẫn trả tiền cho nó, còn khay
        // hệ thống vẫn ghi "Đang dịch". Cùng mẫu với AudioRouter của app TTS.
        _player.PlaybackStopped += (_, e) => { if (e.Exception is not null) _fault = e.Exception; };

        _player.Init(_adapted);
    }

    public string DeviceName => _device.FriendlyName;

    public Exception? Fault => _fault;

    public void Start() => _player.Play();

    public void Stop()
    {
        // Xem chú thích cùng chỗ ở LoopbackSource.Stop().
        if (_disposed) return;
        _player.Stop();
    }

    public void Write(byte[] pcm24k) => _buffer.AddSamples(pcm24k, 0, pcm24k.Length);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _player.Stop(); } catch (Exception) { /* thiết bị có thể đã biến mất */ }
        _player.Dispose();
        // Chỉ dispose wrapper do adapter tạo mới; nếu định dạng khớp thì _adapted CHÍNH LÀ
        // _buffer, mà BufferedWaveProvider không IDisposable — nên phép thử tham chiếu này
        // vừa tránh double-dispose vừa tránh ép kiểu sai.
        if (!ReferenceEquals(_adapted, _buffer) && _adapted is IDisposable wrapper) wrapper.Dispose();
        _device.Dispose();
    }
}
