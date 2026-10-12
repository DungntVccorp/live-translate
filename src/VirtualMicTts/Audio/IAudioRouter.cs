using NAudio.Wave;

namespace VirtualMicTts.Audio;

public interface IAudioRouter
{
    /// <summary>
    /// Phát cùng khối PCM ra thiết bị chính và (nếu có) thiết bị nghe lại. Hoàn thành khi
    /// thiết bị chính phát xong. Lỗi ở nhánh nghe lại không được làm hỏng nhánh chính.
    /// </summary>
    Task PlayAsync(byte[] pcm, WaveFormat sourceFormat, IAudioOutputDevice primary,
                   IAudioOutputDevice? monitor, float monitorVolume, CancellationToken ct);

    void Stop();
}
