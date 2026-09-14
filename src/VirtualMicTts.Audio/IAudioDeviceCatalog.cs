using NAudio.Wave;

namespace VirtualMicTts.Audio;

public interface IAudioOutputDevice : IDisposable
{
    string FriendlyName { get; }

    /// <summary>Định dạng WASAPI shared mode đang dùng. Nguồn phải được resample về đây.</summary>
    WaveFormat MixFormat { get; }

    IWavePlayer CreatePlayer();
}

public interface IAudioDeviceCatalog
{
    /// <summary>Trả về null nếu không tìm thấy — người gọi KHÔNG được fallback sang loa (BB-2).</summary>
    IAudioOutputDevice? FindByNameContains(string? match);

    IAudioOutputDevice? GetDefaultOutput();
}
