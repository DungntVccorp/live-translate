using LiveTranslate.Core;
using NAudio.Wave;

namespace LiveTranslate.Audio;

/// <summary>Ghi PCM 24 kHz mà API trả về thẳng ra file WAV thay vì phát ra loa.</summary>
public sealed class WavFileSink : IAudioSink
{
    private readonly WaveFileWriter _writer;
    private readonly object _gate = new();
    private bool _disposed;

    public WavFileSink(string path)
    {
        _writer = new WaveFileWriter(path, new WaveFormat(LiveMessages.BackRate, 16, 1));
        DeviceName = System.IO.Path.GetFileName(path);
    }

    public string DeviceName { get; }

    public Exception? Fault => null;

    public void Start() { }

    public void Stop() { }

    // Vòng nhận ghi, thread UI dispose — khoá để header WAV không bị chốt giữa lúc đang ghi.
    public void Write(byte[] pcm24k)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _writer.Write(pcm24k, 0, pcm24k.Length);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _writer.Dispose();
        }
    }
}
