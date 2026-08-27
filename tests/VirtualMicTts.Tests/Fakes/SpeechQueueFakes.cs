using NAudio.Wave;
using VirtualMicTts.Audio;
using VirtualMicTts.Core;
using VirtualMicTts.Input;
using VirtualMicTts.Tts;

namespace VirtualMicTts.Tests.Fakes;

/// <summary>Ghi lại mọi hành động theo đúng thứ tự xảy ra. Đây là công cụ chính để kiểm BB-1.</summary>
public sealed class ActionLog
{
    private readonly List<string> _entries = new();
    private readonly object _gate = new();

    public void Add(string entry) { lock (_gate) _entries.Add(entry); }

    public List<string> Entries { get { lock (_gate) return _entries.ToList(); } }

    public int CountOf(string entry) => Entries.Count(e => e == entry);
}

public sealed class FakeClipboardReader : IClipboardReader
{
    private readonly NormalizedText? _result;

    public FakeClipboardReader(NormalizedText? result) => _result = result;

    public int ReadCount { get; private set; }

    public NormalizedText? Read(int maxChars)
    {
        ReadCount++;
        return _result;
    }
}

public sealed class FakeTtsEngine : ITtsEngine
{
    private readonly ActionLog _log;
    private readonly Exception? _throwOnSynthesize;
    private readonly TaskCompletionSource? _blockUntil;

    public FakeTtsEngine(ActionLog log, Exception? throwOnSynthesize = null,
                         TaskCompletionSource? blockUntil = null)
    {
        _log = log;
        _throwOnSynthesize = throwOnSynthesize;
        _blockUntil = blockUntil;
    }

    public TtsVoice? SelectedVoice { get; private set; } = new("Fake Voice", "en-US");

    public IReadOnlyList<TtsVoice> GetVoices() => new[] { new TtsVoice("Fake Voice", "en-US") };

    public void SelectVoice(string? voiceName) { }

    public void SetRate(int rate) { }

    public void SetVolume(int volume) { }

    public bool AutoVoiceEnabled { get; private set; }

    public void ConfigureAutoVoice(bool enabled,
                                   string voiceVi, string voiceEn,
                                   double vietnameseThreshold) => AutoVoiceEnabled = enabled;

    public async Task<SynthesizedAudio> SynthesizeAsync(string text, CancellationToken ct)
    {
        _log.Add("synthesize");
        if (_blockUntil is not null) await _blockUntil.Task.WaitAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (_throwOnSynthesize is not null) throw _throwOnSynthesize;
        return new SynthesizedAudio(new byte[3200], new WaveFormat(16000, 16, 1));
    }

    public void Dispose() { }
}

public sealed class FakeAudioRouter : IAudioRouter
{
    private readonly ActionLog _log;
    private readonly Exception? _throwOnPlay;
    private readonly TaskCompletionSource? _blockUntil;

    public FakeAudioRouter(ActionLog log, Exception? throwOnPlay = null,
                           TaskCompletionSource? blockUntil = null)
    {
        _log = log;
        _throwOnPlay = throwOnPlay;
        _blockUntil = blockUntil;
    }

    public IAudioOutputDevice? LastPrimary { get; private set; }
    public IAudioOutputDevice? LastMonitor { get; private set; }
    public float LastMonitorVolume { get; private set; }

    public async Task PlayAsync(byte[] pcm, WaveFormat sourceFormat, IAudioOutputDevice primary,
                                IAudioOutputDevice? monitor, float monitorVolume, CancellationToken ct)
    {
        _log.Add("play");
        LastPrimary = primary;
        LastMonitor = monitor;
        LastMonitorVolume = monitorVolume;

        if (_blockUntil is not null) await _blockUntil.Task.WaitAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (_throwOnPlay is not null) throw _throwOnPlay;
    }

    public void Stop() => _log.Add("stop");
}

public sealed class FakeHotkeySender : IHotkeySender
{
    private readonly ActionLog _log;

    public FakeHotkeySender(ActionLog log) => _log = log;

    public List<KeyCombo> Pressed { get; } = new();

    public event EventHandler<string>? Blocked;

    public void Press(KeyCombo combo)
    {
        _log.Add("press");
        Pressed.Add(combo);
    }

    public void RaiseBlocked(string message) => Blocked?.Invoke(this, message);
}

/// <summary>Không chờ thật; chỉ ghi lại đã được yêu cầu chờ bao lâu.</summary>
public sealed class FakeClock : IClock
{
    private readonly ActionLog _log;

    public FakeClock(ActionLog log) => _log = log;

    public List<int> Delays { get; } = new();

    public Task DelayAsync(int milliseconds, CancellationToken ct)
    {
        _log.Add($"delay:{milliseconds}");
        Delays.Add(milliseconds);
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}

public sealed class FakeNotifier : IUserNotifier
{
    public List<(NotifyLevel Level, string Message)> Messages { get; } = new();

    public void Notify(NotifyLevel level, string message) => Messages.Add((level, message));
}

/// <summary>
/// Giả lập việc người dùng còn giữ phím tắt kích hoạt. Trả true cho
/// <paramref name="heldForCalls"/> lần gọi đầu rồi false mãi — mô phỏng tay được thả ra.
/// </summary>
public sealed class FakeModifierKeyProbe : IModifierKeyProbe
{
    private readonly ActionLog? _log;
    private int _remaining;

    public FakeModifierKeyProbe(int heldForCalls = 0, ActionLog? log = null)
    {
        _remaining = heldForCalls;
        _log = log;
    }

    public int CallCount { get; private set; }

    public bool AnyModifierHeld()
    {
        CallCount++;
        if (_remaining <= 0) return false;
        _remaining--;
        _log?.Add("modifier-held");
        return true;
    }
}

/// <summary>Luôn báo còn giữ phím — dùng để kiểm đường hết thời gian chờ.</summary>
public sealed class AlwaysHeldModifierKeyProbe : IModifierKeyProbe
{
    public int CallCount { get; private set; }

    public bool AnyModifierHeld()
    {
        CallCount++;
        return true;
    }
}
