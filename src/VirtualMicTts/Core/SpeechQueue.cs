using VirtualMicTts.Audio;
using VirtualMicTts.Config;
using VirtualMicTts.Input;
using VirtualMicTts.Tts;

namespace VirtualMicTts.Core;

public enum SpeechState { Idle, Speaking }

/// <summary>
/// Điều phối một lần đọc. Mọi bất biến an toàn được thực thi ở đây:
/// BB-1 qua khối finally quanh vùng đã bật tool, BB-2/BB-3 qua hai lần kiểm tra sớm.
/// </summary>
/// <remarks>
/// Không tự khóa chống race: <see cref="TriggerAsync"/> chỉ được gọi từ message loop
/// của WinForms (một thread duy nhất).
/// </remarks>
public sealed class SpeechQueue
{
    private readonly IClipboardReader _clipboard;
    private readonly IAudioDeviceCatalog _catalog;
    private readonly ITtsEngine _tts;
    private readonly IAudioRouter _router;
    private readonly IHotkeySender _sender;
    private readonly IClock _clock;
    private readonly IUserNotifier _notifier;
    private readonly Func<AppSettings> _settings;

    private CancellationTokenSource? _cts;
    private KeyCombo? _keyHeldDown;

    public SpeechQueue(
        IClipboardReader clipboard,
        IAudioDeviceCatalog catalog,
        ITtsEngine tts,
        IAudioRouter router,
        IHotkeySender sender,
        IClock clock,
        IUserNotifier notifier,
        Func<AppSettings> settings)
    {
        _clipboard = clipboard;
        _catalog = catalog;
        _tts = tts;
        _router = router;
        _sender = sender;
        _clock = clock;
        _notifier = notifier;
        _settings = settings;
    }

    public SpeechState State { get; private set; } = SpeechState.Idle;

    public event EventHandler<SpeechState>? StateChanged;

    public async Task TriggerAsync()
    {
        // Phanh khẩn cấp: đang đọc thì lần bấm thứ hai là lệnh dừng, không phải lệnh đọc thêm.
        if (_cts is not null)
        {
            _cts.Cancel();
            return;
        }

        var settings = _settings();

        var text = _clipboard.Read(settings.Text.MaxChars);
        if (text is null)
        {
            // BB-3: không bật tool khi không có gì để đọc.
            _notifier.Notify(NotifyLevel.Warning,
                "Clipboard không có text để đọc. Hãy sao chép một đoạn văn bản rồi bấm lại.");
            return;
        }

        if (text.WasTruncated)
        {
            _notifier.Notify(NotifyLevel.Warning,
                $"Đoạn text dài hơn {settings.Text.MaxChars} ký tự nên đã bị cắt bớt.");
        }

        var primary = _catalog.FindByNameContains(settings.Output.DeviceMatch);
        if (primary is null)
        {
            // BB-2: tuyệt đối không fallback sang loa mặc định.
            _notifier.Notify(NotifyLevel.Error,
                $"Không tìm thấy thiết bị '{settings.Output.DeviceMatch}'. " +
                "Hãy kiểm tra VB-CABLE đã được cài và đang bật. Không phát gì để tránh " +
                "âm thanh lọt ra loa.");
            return;
        }

        var monitor = ResolveMonitor(settings);
        var cts = new CancellationTokenSource();
        _cts = cts;
        SetState(SpeechState.Speaking);

        try
        {
            var audio = await _tts.SynthesizeAsync(text.Text, cts.Token).ConfigureAwait(true);

            // Từ đây trở đi tool có thể đã được bật — mọi đường thoát phải tắt lại (BB-1).
            try
            {
                if (settings.RemoteHotkey.Enabled)
                {
                    _sender.Press(settings.RemoteHotkey.Keys);
                    _keyHeldDown = settings.RemoteHotkey.Keys;
                }

                await _clock.DelayAsync(settings.RemoteHotkey.PreDelayMs, cts.Token).ConfigureAwait(true);
                await _router.PlayAsync(audio.Pcm, audio.Format, primary, monitor,
                                        settings.Output.Monitor.Volume, cts.Token).ConfigureAwait(true);
                await _clock.DelayAsync(settings.RemoteHotkey.PostDelayMs, cts.Token).ConfigureAwait(true);
            }
            finally
            {
                _router.Stop();
                ReleaseHeldKey();
            }
        }
        catch (OperationCanceledException)
        {
            _notifier.Notify(NotifyLevel.Info, "Đã dừng đọc.");
        }
        catch (Exception ex)
        {
            _notifier.Notify(NotifyLevel.Error, $"Lỗi khi đọc: {ex.Message}");
        }
        finally
        {
            // Quy tắc sở hữu: catalog trao quyền sở hữu thiết bị cho người resolve nó.
            // AudioRouter cố ý không dispose thiết bị được truyền vào, nên SpeechQueue —
            // nơi đã resolve primary/monitor từ catalog — phải giải phóng chúng ở đây.
            // Đặt trong finally ngoài cùng để mọi nhánh (thành công, lỗi engine/router,
            // hủy giữa chừng) đều giải phóng đúng một lần.
            primary.Dispose();
            monitor?.Dispose();

            _cts = null;
            cts.Dispose();
            SetState(SpeechState.Idle);
        }
    }

    /// <summary>
    /// Gọi từ hook ProcessExit. Nếu tool đang bật thì gửi phím tắt lần cuối (BB-1).
    /// Chạy đồng bộ vì lúc thoát không còn cơ hội await.
    /// </summary>
    public void EmergencyRelease()
    {
        _cts?.Cancel();
        ReleaseHeldKey();
    }

    private void ReleaseHeldKey()
    {
        if (_keyHeldDown is null) return;
        var combo = _keyHeldDown;
        _keyHeldDown = null;
        _sender.Press(combo);
    }

    private IAudioOutputDevice? ResolveMonitor(AppSettings settings)
    {
        if (!settings.Output.Monitor.Enabled) return null;

        return string.IsNullOrWhiteSpace(settings.Output.Monitor.DeviceMatch)
            ? _catalog.GetDefaultOutput()
            : _catalog.FindByNameContains(settings.Output.Monitor.DeviceMatch);
    }

    private void SetState(SpeechState state)
    {
        State = state;
        StateChanged?.Invoke(this, state);
    }
}
