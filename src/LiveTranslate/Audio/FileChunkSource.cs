using LiveTranslate.Core;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace LiveTranslate.Audio;

/// <summary>
/// Đọc một file âm thanh thay cho mic/loopback, đổi về PCM 16-bit mono 16 kHz. Nhịp thời gian
/// thực vẫn do <c>WirePacer</c> của engine lo — nên file được "phát" đúng tốc độ như nghe thật.
/// </summary>
public sealed class FileChunkSource : IAudioChunkSource
{
    private readonly MediaFoundationReader _reader;
    private readonly MediaFoundationResampler _resampler;
    private readonly int _tailBytes;
    private int _tailSent;
    private bool _ended;
    private bool _disposed;

    /// <param name="tail">Hết file thì gửi thêm chừng này im lặng để server trả nốt câu cuối.</param>
    public FileChunkSource(string path, TimeSpan tail)
    {
        MediaFoundationApi.Startup();
        _reader = new MediaFoundationReader(path);
        _resampler = new MediaFoundationResampler(_reader, new WaveFormat(LiveMessages.WireRate, 16, 1))
        {
            ResamplerQuality = 60,
        };
        _tailBytes = (int)(tail.TotalSeconds * WirePacer.BytesPerSecond);
        DeviceName = System.IO.Path.GetFileName(path);
    }

    public string DeviceName { get; }

    public Exception? Fault => null;

    public TimeSpan Position => _reader.CurrentTime;

    public TimeSpan Duration => _reader.TotalTime;

    /// <summary>Đã đọc hết file và gửi xong đuôi im lặng. Đọc được từ thread UI.</summary>
    public bool Done => Volatile.Read(ref _tailSent) >= _tailBytes;

    public void Start() { }

    public void Stop() { }

    public int Read(byte[] chunk)
    {
        if (!_ended)
        {
            var read = _resampler.Read(chunk, 0, chunk.Length);
            if (read > 0) return read;
            _ended = true;
        }

        Array.Clear(chunk);
        Interlocked.Add(ref _tailSent, chunk.Length);
        return chunk.Length;
    }

    // File không tự tích tồn đọng như thiết bị thu: không có gì để bỏ.
    public void DiscardBacklog() { }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _resampler.Dispose();
        _reader.Dispose();
    }
}
