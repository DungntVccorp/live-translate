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

    private volatile CancellationTokenSource? _cts;
    private volatile KeyCombo? _keyHeldDown;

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

        var cts = new CancellationTokenSource();
        _cts = cts;
        IAudioOutputDevice? monitor = null;

        try
        {
            // SetState và ResolveMonitor nằm trong try: cả hai có thể ném (subscriber của
            // StateChanged, hoặc COM khi thiết bị nghe lại vừa bị rút) và nếu thoát ra ngoài
            // TriggerAsync thì _cts sẽ kẹt lại non-null mãi mãi (mọi lần bấm sau bị coi là
            // phanh khẩn cấp) và primary bị rò rỉ.
            SetState(SpeechState.Speaking);
            monitor = ResolveMonitor(settings);

            var audio = await _tts.SynthesizeAsync(text.Text, cts.Token).ConfigureAwait(true);

            // Từ đây trở đi tool có thể đã được bật — mọi đường thoát phải tắt lại (BB-1).
            try
            {
                if (settings.RemoteHotkey.Enabled)
                {
                    // Ghi _keyHeldDown TRƯỚC khi gửi phím: Press() bắn sự kiện Blocked đồng bộ,
                    // nếu subscriber ném thì cờ phải đã được đặt để còn có cơ hội giải phóng sau.
                    // Giải phóng thừa (đã ghi nhưng chưa thực sự bật) chỉ gây bấm thêm một lần vô
                    // hại; bỏ sót giải phóng thì tool kẹt bật vĩnh viễn — hậu quả nặng hơn nhiều.
                    _keyHeldDown = settings.RemoteHotkey.Keys;
                    _sender.Press(settings.RemoteHotkey.Keys);
                }

                await _clock.DelayAsync(settings.RemoteHotkey.PreDelayMs, cts.Token).ConfigureAwait(true);
                await _router.PlayAsync(audio.Pcm, audio.Format, primary, monitor,
                                        settings.Output.Monitor.Volume, cts.Token).ConfigureAwait(true);
                await _clock.DelayAsync(settings.RemoteHotkey.PostDelayMs, cts.Token).ConfigureAwait(true);
            }
            finally
            {
                // Nếu Stop() ném, ReleaseHeldKey() vẫn phải chạy — nếu không cờ kẹt lại non-null
                // và lần TriggerAsync kế tiếp sẽ đảo ngược bất biến (bấm tắt ở đầu, bấm lại bật ở
                // cuối, thay vì bật rồi tắt).
                try { _router.Stop(); }
                finally { ReleaseHeldKey(); }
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
            // hủy giữa chừng) đều giải phóng đúng một lần. Nếu ResolveMonitor chưa kịp chạy
            // hoặc trả về null thì monitor vẫn là null nên không có gì để dispose thừa.
            primary.Dispose();
            monitor?.Dispose();

            _cts = null;
            cts.Dispose();
            SetState(SpeechState.Idle);
        }
    }

    /// <summary>
    /// Gọi từ hook ProcessExit. Nếu tool đang bật thì gửi phím tắt lần cuối (BB-1).
    /// Chạy đồng bộ vì lúc thoát không còn cơ hội await. Có thể chạy trên thread khác với
    /// message loop (ProcessExit không đảm bảo thread), nên phần thân đua với TriggerAsync.
    /// </summary>
    public void EmergencyRelease()
    {
        // Giải phóng phím là hành động bảo vệ BB-1 và không được phụ thuộc vào việc hủy —
        // phải chạy TRƯỚC bất cứ điều gì có thể ném hoặc chặn. Cancel() chạy các callback hủy
        // đăng ký một cách đồng bộ, và callback của AudioRouter gọi WasapiOut.Stop(), vốn join
        // playback thread; nếu callback đó ném thứ gì khác ObjectDisposedException (AggregateException
        // chẳng hạn) hoặc bị treo trên một thiết bị âm thanh chậm/kẹt, đặt ReleaseHeldKey() sau Cancel()
        // sẽ khiến nó không bao giờ chạy — một finally không cứu được trường hợp bị chặn, chỉ đảo thứ
        // tự mới cứu được. Cái giá chấp nhận của việc đảo thứ tự: tool có thể tắt trước khi tối đa một
        // buffer WASAPI (~100ms) âm thanh còn đang chảy vào cable — đây là hướng an toàn vì tool đã
        // ngừng nghe nên không có gì lọt ra; thứ tự cũ rủi ro theo chiều ngược lại (tool vẫn bật thêm
        // một lúc sau khi hủy). catch (Exception) rộng ở cả hai dòng là cố ý, không phải cẩu thả: đây
        // là handler ProcessExit, để throw thoát ra ngoài sẽ chặn đứng các hook đăng ký sau nó — có
        // trường hợp thực sự xảy ra: sau khi thoát êm, finally của Main đã dispose TrayApp, nên nếu lần
        // gửi phím giải phóng này khiến sender bắn sự kiện Blocked, handler của nó sẽ gọi ShowBalloonTip
        // trên một NotifyIcon đã bị dispose.
        try { ReleaseHeldKey(); } catch (Exception) { }
        try { _cts?.Cancel(); } catch (Exception) { }
    }

    /// <summary>
    /// Giải phóng cờ giữ phím một cách nguyên tử. Có thể được gọi đồng thời từ hai thread
    /// (message loop trong finally của TriggerAsync, và ProcessExit qua EmergencyRelease):
    /// Interlocked.Exchange đảm bảo đúng một trong hai lần gọi thấy giá trị non-null và gửi
    /// phím, lần còn lại thấy null và không làm gì — nếu không sẽ có thể gửi phím ba lần
    /// (một số lẻ) khiến tool bị bật lại và kẹt bật vĩnh viễn (BB-1).
    /// </summary>
    private void ReleaseHeldKey()
    {
        var combo = Interlocked.Exchange(ref _keyHeldDown, null);
        if (combo is null) return;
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
