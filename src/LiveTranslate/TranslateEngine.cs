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

    private readonly object _handleGate = new();
    private string? _resumeHandle;

    public TranslateEngine(AppSettings settings, IAudioChunkSource source, IAudioSink sink,
                           TranscriptLog log, Action<string> status)
    {
        _settings = settings;
        _source = source;
        _sink = sink;
        _log = log;
        _status = status;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var clock = new SessionClock(TimeSpan.FromSeconds(_settings.RotateAfterSeconds));
        var gate = new EnergyGate(_settings.GateThreshold,
                                  TimeSpan.FromMilliseconds(_settings.GateHangoverMs));
        var pacer = new WirePacer();
        var policy = new ReconnectPolicy();
        var chunk = new byte[LiveMessages.ChunkBytes];
        var stopwatch = Stopwatch.StartNew();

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
                        LiveMessages.Setup(_settings.TargetLanguageCode,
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
                    await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                    continue;
                }

                clock.SessionOpened(stopwatch.Elapsed);
                _status("Đang dịch");

                var receiving = PumpReceiveAsync(session, clock, policy, stopwatch, ct);
                await PumpSendAsync(session, clock, gate, pacer, chunk, stopwatch, ct)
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
                await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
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
            _status("Đã tắt");
        }
    }

    private async Task PumpSendAsync(LiveSession session, SessionClock clock, EnergyGate gate,
                                     WirePacer pacer, byte[] chunk, Stopwatch stopwatch,
                                     CancellationToken ct)
    {
        while (!ct.IsCancellationRequested
               && session.State == WebSocketState.Open
               && !clock.ShouldRotate(stopwatch.Elapsed))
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

            if (!gate.ShouldSend(chunk.AsSpan(0, read), stopwatch.Elapsed)) continue;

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

    private void Log(Stopwatch stopwatch, string text) =>
        _log.Line(string.Format(CultureInfo.InvariantCulture,
                                "[{0,8:N1}s] {1}", stopwatch.Elapsed.TotalSeconds, text));

    private void Fail(Stopwatch stopwatch, string text)
    {
        Log(stopwatch, text);
        _status("Lỗi: " + text);
    }
}
