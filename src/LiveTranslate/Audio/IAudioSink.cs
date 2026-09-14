namespace LiveTranslate.Audio;

/// <summary>Đích nhận PCM 16-bit mono 24 kHz mà API trả về.</summary>
public interface IAudioSink : IDisposable
{
    string DeviceName { get; }

    void Start();

    void Stop();

    void Write(byte[] pcm24k);
}
