using NAudio.Wave;

namespace VirtualMicTts.Tts;

public sealed record TtsVoice(string Name, string Culture);

/// <summary>PCM đã tách khỏi header WAV, kèm định dạng của nó.</summary>
public sealed record SynthesizedAudio(byte[] Pcm, WaveFormat Format);

public interface ITtsEngine : IDisposable
{
    TtsVoice? SelectedVoice { get; }

    IReadOnlyList<TtsVoice> GetVoices();

    /// <summary>Chọn giọng; nếu không tìm thấy tên đã cho thì fallback sang giọng en đầu tiên.</summary>
    void SelectVoice(string? voiceName);

    void SetRate(int rate);

    void SetVolume(int volume);

    Task<SynthesizedAudio> SynthesizeAsync(string text, CancellationToken ct);
}
