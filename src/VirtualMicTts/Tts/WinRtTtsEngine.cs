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
    private bool _autoVoice;
    private string _voiceVi = "";
    private string _voiceEn = "";
    private double _vietnameseThreshold = 0.05;

    public TtsVoice? SelectedVoice { get; private set; }

    /// <summary>
    /// Tên giọng thực sự dùng ở lần tổng hợp gần nhất. Khác <see cref="SelectedVoice"/> khi
    /// tự chọn giọng đang bật. Phơi ra để test kiểm được, và để chẩn đoán khi đọc sai giọng.
    /// </summary>
    public string? LastUsedVoiceName { get; private set; }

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

    public void ConfigureAutoVoice(bool enabled,
                                   string voiceVi, string voiceEn,
                                   double vietnameseThreshold)
    {
        _autoVoice = enabled;
        _voiceVi = voiceVi;
        _voiceEn = voiceEn;
        _vietnameseThreshold = vietnameseThreshold;
    }

    public async Task<SynthesizedAudio> SynthesizeAsync(string text, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            ApplyAutoVoice(text);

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

    /// <summary>
    /// Đặt giọng theo ngôn ngữ chủ đạo của <paramref name="text"/>. Không đổi
    /// <see cref="SelectedVoice"/> — thuộc tính đó giữ nghĩa "giọng đã cấu hình/chọn tay", và
    /// cả cảnh báo lúc khởi động lẫn dấu tick trên tray đều dựa vào nó.
    /// </summary>
    private void ApplyAutoVoice(string text)
    {
        // Gọi trong vùng semaphore, ngay trước khi tổng hợp: gán Voice giữa lúc đang tổng hợp
        // là đúng cái race mà việc khóa menu Giọng lúc đang đọc đã cố tránh.
        if (_autoVoice)
        {
            var wanted = LanguageDetector.Detect(text, _vietnameseThreshold) == "vi" ? _voiceVi : _voiceEn;

            if (!string.IsNullOrWhiteSpace(wanted))
            {
                var match = SpeechSynthesizer.AllVoices.FirstOrDefault(
                    v => string.Equals(v.DisplayName, wanted, StringComparison.OrdinalIgnoreCase));

                if (match is not null)
                {
                    _synth.Voice = match;
                    LastUsedVoiceName = match.DisplayName;
                    return;
                }
            }

            // Chưa cấu hình giọng cho ngôn ngữ này, hoặc giọng đã cấu hình không tồn tại trên
            // máy (chưa cài gói ngôn ngữ). Lùi về giọng đã chọn — vẫn đọc được, chỉ là sai âm
            // vị. Việc báo cho người dùng là của Program.cs, không phải của engine.
        }

        // Khối phục hồi này PHẢI chạy cả khi tự chọn giọng vừa bị tắt (_autoVoice == false),
        // không chỉ khi giọng cấu hình cho ngôn ngữ đang thiếu: nếu return sớm ở nhánh trên,
        // giọng tự chọn của lần đọc trước sẽ bị bỏ sót lại trên _synth, và câu tiếp theo — dù
        // đã tắt tự chọn — vẫn bị đọc bằng giọng cũ đó.
        if (SelectedVoice is { } fallback)
        {
            var info = SpeechSynthesizer.AllVoices.FirstOrDefault(
                v => string.Equals(v.DisplayName, fallback.Name, StringComparison.OrdinalIgnoreCase));
            if (info is not null) _synth.Voice = info;
        }

        // Lấy từ giọng thực sự đang gán trên synthesizer, không phải từ SelectedVoice: để
        // thuộc tính này không thể nói sai trên bất kỳ nhánh nào, kể cả khi fallback ở trên
        // không tìm thấy giọng khớp và _synth.Voice vẫn còn giữ giọng của lần đọc trước.
        LastUsedVoiceName = _synth.Voice.DisplayName;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _synth.Dispose();
        _gate.Dispose();
    }
}
