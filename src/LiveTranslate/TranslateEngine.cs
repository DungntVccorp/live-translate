using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using LiveTranslate.Audio;
using LiveTranslate.Config;
using LiveTranslate.Core;
using LiveTranslate.Net;

namespace LiveTranslate;

/// <summary>
/// Nối mọi thứ lại: bắt tiếng, lọc, đặt nhịp, gửi, nhận, phát, xoay phiên.
/// </summary>
/// <remarks>
/// Lớp này CỐ Ý không có quyết định nào của riêng nó — nhịp ở <see cref="WirePacer"/>, lọc ở
/// <see cref="EnergyGate"/>, xoay phiên ở <see cref="SessionClock"/>, giao thức ở
/// <see cref="LiveMessages"/>, nối lại ở <see cref="ReconnectPolicy"/>. Tất cả những chỗ đó
/// đều được test kín. Nhờ vậy chỗ này chỉ là dây nối, và dây nối thì kiểm bằng chạy thật.
/// </remarks>
public sealed class TranslateEngine
{
    private readonly AppSettings _settings;
    private readonly IAudioChunkSource _source;
    private readonly IAudioSink _sink;
    private readonly TranscriptLog _log;
    private readonly Action<string> _status;
    private readonly Func<bool>? _talkHeld;
    private readonly TimeSpan _tail;

    /// <summary>
    /// Sau đuôi nhả phím, gửi chừng này số 0 đúng nhịp để server trả nốt câu cuối. 1000 ms là giá
    /// trị đã đo (spike chiều nói): ra trọn câu sau ~1,9s; <c>audioStreamEnd</c> thì không.
    /// </summary>
    private static readonly TimeSpan FlushAfterTalk = TimeSpan.FromMilliseconds(1000);

    /// <summary>
    /// Tiếng ra khỏi <c>CaptureSource</c> trễ ~1s so với lúc thu: <c>MediaFoundationResampler</c> kéo
    /// nguồn từng khối 1 giây (sourceBuffer = AverageBytesPerSecond, cố định trong NAudio). Phím thì
    /// xét theo giờ thực, nên đuôi phải cộng thêm chừng này — không thì ~0,7s cuối câu thành số 0.
    /// </summary>
    /// <remarks>
    /// ponytail: hằng ước lượng (đo 0,75–1,05s), checklist tay Step 2 bắt nếu lệch. Muốn bỏ hẳn
    /// độ trễ thì thay resampler bằng WdlResamplingSampleProvider — đụng cả chiều nghe.
    /// </remarks>
    private static readonly TimeSpan ResamplerLag = TimeSpan.FromMilliseconds(1000);

    private readonly object _handleGate = new();
    private string? _resumeHandle;

    /// <param name="talkHeld">Phím push-to-talk có đang giữ không. null = gửi liên tục, đúng hành
    /// vi chiều nghe; khác null = chỉ gửi trong lượt nói, xem <see cref="PushToTalkGate"/>.</param>
    /// <param name="tailMs">Đuôi sau khi nhả phím. Chỉ có nghĩa khi <paramref name="talkHeld"/> khác null.</param>
    public TranslateEngine(AppSettings settings, IAudioChunkSource source, IAudioSink sink,
                           TranscriptLog log, Action<string> status,
                           Func<bool>? talkHeld = null, int tailMs = 0)
    {
        _settings = settings;
        _source = source;
        _sink = sink;
        _log = log;
        _status = status;
        _talkHeld = talkHeld;
        _tail = TimeSpan.FromMilliseconds(tailMs);
    }

    /// <summary>
    /// Vì sao engine tự dừng, hoặc null nếu nó dừng vì người dùng bấm Tắt.
    /// </summary>
    /// <remarks>
    /// Người dùng đang NGHE chứ không nhìn khay hệ thống. Không có chỗ này thì hết quota hay
    /// nối lại thất bại chỉ biểu hiện thành "tự nhiên hết tiếng", và phản xạ tự nhiên là bấm
    /// Bật lại — mở phiên mới trên đúng cái key vừa hết quota.
    /// </remarks>
    public string? FailureReason { get; private set; }

    public async Task RunAsync(CancellationToken ct)
    {
        var clock = new SessionClock(TimeSpan.FromSeconds(_settings.RotateAfterSeconds));
        var gate = new EnergyGate(_settings.GateThreshold,
                                  TimeSpan.FromMilliseconds(_settings.GateHangoverMs));
        var pacer = new WirePacer();
        var policy = new ReconnectPolicy();
        var chunk = new byte[LiveMessages.ChunkBytes];
        var stopwatch = Stopwatch.StartNew();

        // Tạo MỘT lần ngoài vòng phiên: giữ phím qua mốc xoay phiên 510s vẫn là cùng một lượt nói.
        var ptt = _talkHeld is null ? null : new PushToTalkGate(_tail + ResamplerLag, FlushAfterTalk);

        try
        {
            // Start() nằm TRONG try: nếu _sink.Start() ném mà _source.Start() đã chạy xong thì
            // không có finally nào gọi Stop(), và CABLE Input cứ thế ghi âm mãi sau khi app đã
            // bỏ cuộc. NAudio ném MmException khi thiết bị bận — không phải giả thuyết.
            // Stop() trên thứ chưa Start() là vô hại ở NAudio (cả hai đều kiểm trạng thái trước).
            _source.Start();
            _sink.Start();
            Log(stopwatch, $"bắt {_source.DeviceName} → phát {_sink.DeviceName}");

            while (!ct.IsCancellationRequested)
            {
                LiveSession session;
                try
                {
                    session = await LiveSession.OpenAsync(
                        _settings.ApiKey,
                        LiveMessages.Setup(_settings.Model,
                                           _settings.TargetLanguageCode,
                                           _settings.EchoTargetLanguage,
                                           ReadHandle()),
                        line => Log(stopwatch, line),
                        ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (!policy.ShouldRetry(ex.Message))
                    {
                        Fail(stopwatch, $"không mở được phiên: {ex.Message}");
                        return;
                    }
                    Log(stopwatch, $"mở phiên hỏng, thử lại: {ex.Message}");
                    await Task.Delay(Backoff(policy.ConsecutiveFailures), ct).ConfigureAwait(false);
                    continue;
                }

                clock.SessionOpened(stopwatch.Elapsed);
                _status("Đang dịch");

                var receiving = PumpReceiveAsync(session, clock, policy, stopwatch, ct);
                await PumpSendAsync(session, clock, gate, ptt, pacer, chunk, receiving, stopwatch, ct)
                    .ConfigureAwait(false);

                // Đóng TRƯỚC, chờ vòng nhận SAU. CloseOutputAsync trả về ngay nên vòng nhận
                // nhận được frame Close và tự kết thúc — xem remarks của LiveSession.CloseAsync.
                await session.CloseAsync(CancellationToken.None).ConfigureAwait(false);
                try
                {
                    await receiving.WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None)
                                   .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Hết 2 giây mà vòng nhận chưa dứt (server im), hoặc nó hỏng vì lý do khác.
                    // Cả hai đều KHÔNG được giết cả buổi họp: bỏ nó lại rồi đi tiếp xuống phần
                    // xoay phiên / nối lại ngay dưới.
                    //
                    // Không bắt ở đây thì TimeoutException trồi thẳng ra khỏi RunAsync, vì khối
                    // catch ngoài cùng chỉ bắt OperationCanceledException. Mà đường này chạy ở
                    // MỖI lần xoay phiên — 510 giây một lần, mỗi buổi họp hàng chục lần.
                    Log(stopwatch, $"vòng nhận không dứt gọn: {ex.Message}");
                }

                var reason = session.CloseReason;
                await session.DisposeAsync().ConfigureAwait(false);

                if (ct.IsCancellationRequested) break;

                // Thiết bị chết thì xoay phiên hay nối lại đều vô nghĩa: WasapiOut gắn cứng vào
                // MMDevice đã chết, cắm lại cũng không cứu được. Phải dừng và nói ra.
                var deviceFault = _source.Fault ?? _sink.Fault;
                if (deviceFault is not null)
                {
                    Fail(stopwatch, $"thiết bị âm thanh đã ngắt: {deviceFault.Message}");
                    return;
                }

                // Hỏi luật chí mạng TRƯỚC khi hỏi xoay phiên. Ngược lại thì một close 1011 rơi
                // đúng lúc cờ goAway đang bật sẽ bị nhánh xoay phiên nuốt mất, và app mở phiên
                // mới trên một key đã hết quota — đúng vòng lặp mà luật này sinh ra để chặn.
                if (ReconnectPolicy.IsFatal(reason))
                {
                    Fail(stopwatch, "hết quota, đã dừng. Kiểm tra hạn mức của API key.");
                    return;
                }

                if (clock.ShouldRotate(stopwatch.Elapsed))
                {
                    Log(stopwatch, "xoay sang phiên mới");
                    continue;
                }

                if (!policy.ShouldRetry(reason))
                {
                    Fail(stopwatch, ReconnectPolicy.IsFatal(reason)
                        ? "hết quota, đã dừng. Kiểm tra hạn mức của API key."
                        : $"nối lại thất bại {ReconnectPolicy.MaxConsecutiveFailures} lần liên tiếp, đã dừng.");
                    return;
                }

                Log(stopwatch, $"phiên đứt ({reason}), nối lại");
                await Task.Delay(Backoff(policy.ConsecutiveFailures), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Người dùng bấm Tắt dịch. Đây là đường thoát bình thường, không phải lỗi.
        }
        finally
        {
            _source.Stop();
            _sink.Stop();

            // Không ghi đè trạng thái lỗi. Fail() vừa đặt "Lỗi: ..." và finally chạy ngay sau
            // đó vài mili-giây; vô điều kiện thì dòng lỗi bị xoá trước khi ai kịp đọc.
            if (FailureReason is null) _status("Đã tắt");
        }
    }

    private async Task PumpSendAsync(LiveSession session, SessionClock clock, EnergyGate gate,
                                     PushToTalkGate? ptt, WirePacer pacer, byte[] chunk,
                                     Task receiving, Stopwatch stopwatch, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested
               && session.State == WebSocketState.Open
               && !clock.ShouldRotate(stopwatch.Elapsed)
               && _source.Fault is null && _sink.Fault is null
               // Vòng nhận chết sớm (ổ đĩa đầy khi ghi transcript, payload hỏng) thì gửi tiếp chỉ
               // là đốt tiền: không audio về, không transcript, tới tận lần xoay phiên sau.
               && !receiving.IsCompleted)
        {
            // Đồng hồ thực, KHÔNG phải mức đầy của buffer. Xem remarks của WirePacer.
            if (!pacer.MayProduce(stopwatch.Elapsed))
            {
                await Task.Delay(10, ct).ConfigureAwait(false);
                continue;
            }

            var read = _source.Read(chunk);
            if (read <= 0)
            {
                await Task.Delay(10, ct).ConfigureAwait(false);
                continue;
            }

            // Ghi nhận đã sản xuất dù có gửi hay không: byte bị cổng chặn vẫn tiêu thụ thời
            // gian thực, nên vẫn phải trừ vào ngân sách.
            pacer.Produced(read);

            // Hỏi phím SAU khi đã đọc: không giữ phím vẫn phải đọc, không thì buffer 10 giây của
            // CaptureSource tích tiếng cũ và lần nhấn sau gửi câu lẩm bẩm của mấy giây trước.
            var flush = false;
            if (ptt is not null)
            {
                var decision = ptt.Next(_talkHeld!(), stopwatch.Elapsed);
                // Không giữ phím thì xả luôn phần tồn: lúc nhấn, tiếng đọc ra trễ tối đa một chunk.
                if (decision == TalkDecision.Drop)
                {
                    _source.DiscardBacklog();
                    continue;
                }

                if (decision == TalkDecision.EndTurn)
                {
                    _source.DiscardBacklog();
                    Log(stopwatch, "nhả phím — hết lượt");
                    continue;
                }

                if (decision == TalkDecision.Flush)
                {
                    // Xoá tiếng mic vừa đọc: pha này gửi im lặng THẬT, không lọt tiếng nào sau khi
                    // nhả phím. Bỏ qua EnergyGate — nó sẽ chặn chunk số 0 và làm lệch hangover.
                    Array.Clear(chunk, 0, read);
                    flush = true;
                }
            }

            if (!flush && !gate.ShouldSend(chunk.AsSpan(0, read), stopwatch.Elapsed)) continue;

            try
            {
                await session.SendAudioAsync(chunk, read, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log(stopwatch, $"gửi hỏng: {ex.Message}");
                return;
            }
        }
    }

    private async Task PumpReceiveAsync(LiveSession session, SessionClock clock,
                                        ReconnectPolicy policy, Stopwatch stopwatch,
                                        CancellationToken ct)
    {
        await foreach (var ev in session.ReceiveAsync(ct).ConfigureAwait(false))
        {
            if (ev.SetupComplete)
            {
                // Xoá bộ đếm hỏng Ở ĐÂY chứ không phải lúc bắt tay xong: bắt tay thành công mới
                // chỉ chứng minh mạng thông, còn setupComplete mới chứng minh server CHẤP NHẬN
                // cấu hình của ta. Xoá sớm thì một lỗi giao thức dai dẳng — như 1007
                // InvalidPayloadData đã gặp thật ở spike — sẽ đưa bộ đếm về 0 mỗi vòng và app
                // nối lại vô hạn, người dùng không bao giờ được báo là hỏng.
                policy.Reset();
                Log(stopwatch, "phiên sẵn sàng");
            }

            if (ev.GoAwayTimeLeft is not null)
            {
                // Lưới an toàn. Ở cấu hình mặc định ta đã xoay ở 510s nên không bao giờ tới đây.
                Log(stopwatch, $"goAway (timeLeft={ev.GoAwayTimeLeft}) — xoay phiên sớm");
                clock.GoAwayReceived();
            }

            if (ev.ResumptionHandle is not null) WriteHandle(ev.ResumptionHandle);

            if (ev.Audio is not null) _sink.Write(ev.Audio);

            if (ev.InputTranscript is not null)
                Log(stopwatch, $"GỐC  [{ev.InputLanguage ?? "?"}] {ev.InputTranscript}");

            if (ev.OutputTranscript is not null)
                Log(stopwatch, $"DỊCH {ev.OutputTranscript}");
        }
    }

    // Handle được ghi từ vòng nhận và đọc từ vòng mở phiên — hai thread khác nhau.
    private string? ReadHandle() { lock (_handleGate) return _resumeHandle; }
    private void WriteHandle(string value) { lock (_handleGate) _resumeHandle = value; }

    /// <summary>Chờ lâu dần giữa các lần thử lại: 1, 2, 4, 8 giây.</summary>
    /// <remarks>
    /// Chờ phẳng 1 giây nghĩa là bỏ cuộc sau ~4 giây. Một lần WiFi chuyển access point là
    /// 10-30 giây, nên chờ phẳng biến một cái chớp mắt của mạng thành mất cả buổi họp.
    ///
    /// Ngân sách THẬT là <b>~15 giây</b>, không phải 31. <c>ReconnectPolicy.ShouldRetry</c> tăng
    /// bộ đếm TRƯỚC khi so sánh (<c>++_failures &lt; 5</c>), nên khi bộ đếm chạm 5 thì nó trả
    /// false và code rẽ thẳng sang <c>Fail()</c> — <c>Backoff</c> chỉ bao giờ được gọi với 1, 2,
    /// 3, 4. Nấc 16 giây ở đây là code chết với <c>MaxConsecutiveFailures = 5</c>; nó còn đó để
    /// nâng hằng số kia lên 6 là ngân sách thành 31 giây mà không phải đụng gì khác.
    /// Xem đặc tả mục 7, đoạn "ngân sách thời gian khi mất mạng".
    /// </remarks>
    private static TimeSpan Backoff(int consecutiveFailures) =>
        TimeSpan.FromSeconds(1 << Math.Clamp(consecutiveFailures - 1, 0, 4));

    private void Log(Stopwatch stopwatch, string text) =>
        _log.Line(string.Format(CultureInfo.InvariantCulture,
                                "[{0,8:N1}s] {1}", stopwatch.Elapsed.TotalSeconds, text));

    private void Fail(Stopwatch stopwatch, string text)
    {
        Log(stopwatch, text);
        FailureReason = text;
        _status("Lỗi: " + text);
    }
}
