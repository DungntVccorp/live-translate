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

    /// <summary>
    /// Cấu hình việc tự chọn giọng theo ngôn ngữ chủ đạo của text.
    /// </summary>
    /// <remarks>
    /// Đặt ở tầng engine chứ không ở <c>SpeechQueue</c> dù chỗ đó đã có sẵn cấu hình: giữ
    /// <c>SpeechQueue</c> đóng băng đáng giá hơn, vì nó là file mang cả bốn bất biến an toàn.
    /// Ngưỡng truyền vào đây thay vì để engine đọc <c>AppSettings</c>, để tầng TTS không phụ
    /// thuộc tầng cấu hình.
    /// </remarks>
    void ConfigureAutoVoice(bool enabled,
                            string voiceVi, string voiceEn,
                            double vietnameseThreshold);

    Task<SynthesizedAudio> SynthesizeAsync(string text, CancellationToken ct);
}
