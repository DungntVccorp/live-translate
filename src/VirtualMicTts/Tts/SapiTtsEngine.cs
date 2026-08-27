using System.Speech.Synthesis;
using NAudio.Wave;

namespace VirtualMicTts.Tts;

/// <summary>
/// SAPI5 qua System.Speech. SpeechSynthesizer không thread-safe nên mọi lần tổng hợp
/// được tuần tự hóa bằng semaphore.
/// </summary>
public sealed class SapiTtsEngine : ITtsEngine
{
    private readonly SpeechSynthesizer _synth = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public TtsVoice? SelectedVoice { get; private set; }

    public IReadOnlyList<TtsVoice> GetVoices() =>
        _synth.GetInstalledVoices()
              .Where(v => v.Enabled)
              .Select(v => new TtsVoice(v.VoiceInfo.Name, v.VoiceInfo.Culture.Name))
              .ToList();

    public void SelectVoice(string? voiceName)
    {
        var voices = GetVoices();
        if (voices.Count == 0)
            throw new InvalidOperationException("Máy không có giọng TTS nào khả dụng.");

        var picked =
            voices.FirstOrDefault(v => string.Equals(v.Name, voiceName, StringComparison.OrdinalIgnoreCase))
            ?? voices.FirstOrDefault(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            ?? voices[0];

        _synth.SelectVoice(picked.Name);
        SelectedVoice = picked;
    }

    public void SetRate(int rate) => _synth.Rate = Math.Clamp(rate, -10, 10);

    public void SetVolume(int volume) => _synth.Volume = Math.Clamp(volume, 0, 100);

    /// <summary>
    /// Không làm gì: engine này sắp bị xoá (Task 7) và chưa bao giờ dùng được giọng tiếng Việt,
    /// nên tự chọn giọng ở đây là vô nghĩa. Chỉ tồn tại để interface đủ thành viên.
    /// </summary>
    public void ConfigureAutoVoice(bool enabled,
                                   string voiceVi, string voiceEn,
                                   double vietnameseThreshold)
    {
    }

    public async Task<SynthesizedAudio> SynthesizeAsync(string text, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();

                using var wav = new MemoryStream();
                _synth.SetOutputToWaveStream(wav);
                try
                {
                    _synth.Speak(text);
                }
                finally
                {
                    _synth.SetOutputToNull();
                }

                ct.ThrowIfCancellationRequested();

                wav.Position = 0;
                using var reader = new WaveFileReader(wav);
                var format = reader.WaveFormat;
                using var pcm = new MemoryStream();
                reader.CopyTo(pcm);

                return new SynthesizedAudio(pcm.ToArray(), format);
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _synth.Dispose();
        _gate.Dispose();
    }
}
