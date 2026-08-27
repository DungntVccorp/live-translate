using NAudio.Wave;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace VirtualMicTts.Tts;

/// <summary>
/// TTS qua WinRT <c>Windows.Media.SpeechSynthesis</c>. Thay cho <c>SapiTtsEngine</c> vì
/// <c>System.Speech</c> chỉ thấy giọng đăng ký ở <c>HKLM\SOFTWARE\Microsoft\Speech\Voices</c>,
/// còn gói ngôn ngữ cài thêm — gồm vi-VN — chỉ đăng ký vào <c>Speech_OneCore\Voices</c>.
/// Đo trên máy đích: SAPI thấy 12 giọng, WinRT thấy 31.
/// </summary>
/// <remarks>
/// <c>SpeechSynthesizer</c> của WinRT cũng không thread-safe và <c>SynthesizeAsync</c> vẫn bị
/// gọi từ thread pool, nên giữ nguyên semaphore tuần tự hoá như engine cũ.
/// </remarks>
public sealed class WinRtTtsEngine : ITtsEngine
{
    private readonly SpeechSynthesizer _synth = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public TtsVoice? SelectedVoice { get; private set; }

    public IReadOnlyList<TtsVoice> GetVoices() =>
        SpeechSynthesizer.AllVoices
            .Select(v => new TtsVoice(v.DisplayName, v.Language))
            .ToList();

    public void SelectVoice(string? voiceName)
    {
        var picked = PickVoice(voiceName);
        _synth.Voice = picked.Info;
        SelectedVoice = picked.Voice;
    }

    public void SetRate(int rate) => _synth.Options.SpeakingRate = SpeakingRateMap.ToSpeakingRate(rate);

    public void SetVolume(int volume) => _synth.Options.AudioVolume = Math.Clamp(volume, 0, 100) / 100.0;

    public async Task<SynthesizedAudio> SynthesizeAsync(string text, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();

            using var speech = await _synth.SynthesizeTextToStreamAsync(text).AsTask(ct)
                                           .ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();

            // Đọc bằng DataReader thuần WinRT thay vì AsStreamForRead(): tránh phụ thuộc vào
            // extension method mà tuỳ phiên bản CsWinRT có thể không nạp được. Cách này đã
            // được kiểm chứng bằng script spike trước khi viết engine.
            var size = (uint)speech.Size;
            using var reader = new DataReader(speech.GetInputStreamAt(0));
            await reader.LoadAsync(size).AsTask(ct).ConfigureAwait(false);
            var wav = new byte[size];
            reader.ReadBytes(wav);

            ct.ThrowIfCancellationRequested();

            // Đọc định dạng từ header thay vì giả định 16 kHz mono (spec §3.1): giọng khác nhau
            // có thể ra sample rate khác nhau, và đoán sai thì phát nhiễu vào cable.
            using var wavStream = new MemoryStream(wav, writable: false);
            using var wavReader = new WaveFileReader(wavStream);
            var format = wavReader.WaveFormat;
            using var pcm = new MemoryStream();
            wavReader.CopyTo(pcm);

            return new SynthesizedAudio(pcm.ToArray(), format);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Tìm giọng theo tên, lùi về giọng en đầu tiên, rồi lùi về giọng bất kỳ. Trả về cả đối
    /// tượng WinRT (để gán) và bản ghi của ta (để phơi ra ngoài).
    /// </summary>
    private static (VoiceInformation Info, TtsVoice Voice) PickVoice(string? voiceName)
    {
        var all = SpeechSynthesizer.AllVoices;
        if (all.Count == 0)
            throw new InvalidOperationException("Máy không có giọng TTS nào khả dụng.");

        var info =
            all.FirstOrDefault(v => string.Equals(v.DisplayName, voiceName,
                                                  StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(v => v.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            ?? all[0];

        return (info, new TtsVoice(info.DisplayName, info.Language));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _synth.Dispose();
        _gate.Dispose();
    }
}
