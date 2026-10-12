using LiveTranslate.Audio;
using LiveTranslate.Config;
using NAudio.CoreAudioApi;

namespace LiveTranslate;

/// <summary>
/// Vòng đời của MỘT chiều dịch: mượn thiết bị, chạy engine, trả lại. Tách khỏi <see cref="TrayApp"/>
/// để có hai instance — chiều nghe và chiều nói — bật, tắt và tự chết độc lập với nhau.
/// </summary>
internal sealed class TranslationRun : IDisposable
{
    private readonly string _logSuffix;
    private readonly string _keyPrefix;
    private readonly bool _loopback;
    private readonly string _logDirectory;
    private readonly Control _marshaller;
    private readonly Action<string> _status;
    private readonly Action<string?> _ended;

    private CancellationTokenSource? _cancel;
    private Task? _running;
    private TranscriptLog? _log;
    private CaptureSource? _source;
    private TranslateStreamPlayer? _sink;
    private TranslateEngine? _engine;
    private bool _disposed;

    /// <param name="logSuffix">Hậu tố file transcript: "nghe" / "noi".</param>
    /// <param name="keyPrefix">Tiền tố khoá cấu hình trong thông điệp lỗi: "" / "speak.".</param>
    /// <param name="loopback">true: bắt loopback một thiết bị PHÁT (chiều nghe). false: thu mic.</param>
    /// <param name="marshaller">Control có handle, để đưa lời gọi từ thread engine về thread UI.</param>
    /// <param name="status">Trạng thái ngắn cho tooltip. Gọi được từ thread bất kỳ.</param>
    /// <param name="ended">Lần chạy TỰ kết thúc (không phải do <see cref="Stop"/>); đối số là lý do
    /// hỏng hoặc null. Luôn gọi trên thread UI.</param>
    public TranslationRun(string logSuffix, string keyPrefix, bool loopback, string logDirectory,
                          Control marshaller, Action<string> status, Action<string?> ended)
    {
        _logSuffix = logSuffix;
        _keyPrefix = keyPrefix;
        _loopback = loopback;
        _logDirectory = logDirectory;
        _marshaller = marshaller;
        _status = status;
        _ended = ended;
    }

    public bool Running => _running is { IsCompleted: false };

    /// <returns>Thông điệp lỗi cho người dùng, hoặc null nếu đã bật.</returns>
    /// <remarks>KHÔNG tự kiểm cấu hình: <see cref="TrayApp"/> gọi <c>ValidateBeforeStart</c> trước.</remarks>
    public string? Start(AppSettings settings, Func<bool>? talkHeld = null, int tailMs = 0)
    {
        // Lần chạy trước có thể đã TỰ chết (TranslateEngine.Fail: hết quota, hoặc nối lại thất
        // bại đủ số lần) mà Finished chưa kịp chạy: Running thành false ngay khi Task hoàn tất,
        // còn Finished phải đi vòng qua thread UI. Bấm nút đúng trong khoảng hở đó mà không dọn
        // trước thì hai MMDevice, file log và CancellationTokenSource của lần cũ bị ghi đè mất
        // tham chiếu — không ai dispose chúng nữa cho tới khi tắt app.
        Cleanup();

        using var enumerator = new MMDeviceEnumerator();

        // Chiều nghe bắt loopback, tức là bắt cái đang PHÁT ra một endpoint; chiều nói thu mic.
        var flow = _loopback ? DataFlow.Render : DataFlow.Capture;

        var captureDevice = DeviceLookup.Find(enumerator, flow, settings.CaptureDeviceMatch);
        if (captureDevice is null)
            return NotFound(enumerator, flow, _keyPrefix + "capture.deviceMatch", settings.CaptureDeviceMatch);

        var outputDevice = DeviceLookup.Find(enumerator, DataFlow.Render, settings.OutputDeviceMatch);
        if (outputDevice is null)
        {
            captureDevice.Dispose();
            return NotFound(enumerator, DataFlow.Render, _keyPrefix + "output.deviceMatch", settings.OutputDeviceMatch);
        }

        // SettingsValidator kiểm hai CHUỖI khớp. Đây là phép kiểm thật: hai chuỗi khác nhau vẫn có
        // thể phân giải về cùng một thiết bị, và khi đó bản dịch tự quay vào đầu vào thành vòng lặp.
        // Chỉ chiều nghe cần: chiều nói tìm mic trong danh sách THU, không thể trùng thiết bị PHÁT.
        if (_loopback && string.Equals(captureDevice.FriendlyName, outputDevice.FriendlyName, StringComparison.Ordinal))
        {
            var name = captureDevice.FriendlyName;
            captureDevice.Dispose();
            outputDevice.Dispose();
            return $"Cả hai chuỗi khớp đều trỏ về \"{name}\".\n\n"
                 + "Bản dịch sẽ bị bắt lại rồi dịch tiếp, thành vòng lặp vô hạn. "
                 + "Sửa capture.deviceMatch hoặc output.deviceMatch trong settings.json.";
        }

        try
        {
            _source = new CaptureSource(captureDevice, _loopback);
            _sink = new TranslateStreamPlayer(outputDevice);
            _log = TranscriptLog.Create(_logDirectory, DateTime.Now, _logSuffix);

            // Giữ engine lại chứ không để nó là biến cục bộ: Finished phải đọc được
            // FailureReason để biết engine tự chết vì lý do gì.
            _engine = new TranslateEngine(settings, _source, _sink, _log, _status, talkHeld, tailMs);
            _cancel = new CancellationTokenSource();
            _running = _engine.RunAsync(_cancel.Token);
        }
        catch (Exception ex)
        {
            // Dựng thiết bị là code ĐỒNG BỘ chạy thẳng trong trình xử lý sự kiện của menu.
            // NAudio ném khi thiết bị đang bận hoặc vừa bị rút ra; không bắt ở đây thì ngoại lệ
            // rơi thẳng vào message loop của WinForms và sập cả app — thay vì một hộp thoại như
            // mọi đường từ chối khác ở trên.
            //
            // Thiết bị nào chưa kịp có lớp nào nhận quyền sở hữu thì phải tự trả lại ở đây.
            if (_source is null) captureDevice.Dispose();
            if (_sink is null) outputDevice.Dispose();
            Cleanup();
            return $"Không mở được thiết bị âm thanh.\n\n{ex.Message}";
        }

        // Engine có thể tự dừng mà KHÔNG ai bấm nút: hết quota, hoặc nối lại thất bại đủ số lần
        // (xem TranslateEngine.Fail). Khi đó Task kết thúc BÌNH THƯỜNG, không ném gì cả — nên nếu
        // không theo dõi ở đây thì menu vẫn ghi "Tắt dịch" trong khi đã chết, và nguồn/đích/log
        // không ai dọn. Task cũng có thể fault: RunAsync là async nên ngoại lệ đồng bộ bên trong
        // nó bị gói vào Task chứ không ném ra chỗ gọi. Cả hai trường hợp đều về Finished.
        var started = _running;
        _ = started.ContinueWith(
            t =>
            {
                if (_disposed) return;
                try { _marshaller.BeginInvoke(() => Finished(started, t)); }
                catch (ObjectDisposedException) { /* app đang thoát, không còn gì để cập nhật */ }
            },
            TaskScheduler.Default);

        _status("Đang dịch");
        return null;
    }

    /// <summary>Một lần chạy tự kết thúc, không phải do người dùng bấm Tắt.</summary>
    private void Finished(Task started, Task done)
    {
        // Người dùng đã bấm Tắt rồi thì Stop() dọn xong và đặt _running = null. So sánh tham
        // chiếu chứ không chỉ kiểm null: một lần chạy cũ không được dọn nhầm lần chạy mới.
        if (!ReferenceEquals(_running, started)) return;

        // Hai đường hỏng khác nhau. Task fault là ngoại lệ không ai bắt; còn engine tự dừng có
        // chủ đích qua Fail() — hết quota, nối lại thất bại, thiết bị ngắt — thì kết thúc BÌNH
        // THƯỜNG nên done.Exception là null. Phải đọc FailureReason TRƯỚC Stop(), vì Stop() gọi
        // Cleanup() và Cleanup() bỏ _engine đi.
        var reason = done.Exception is not null
            ? done.Exception.GetBaseException().Message
            : _engine?.FailureReason;

        Stop();

        // Sau Stop(), vì Stop() vừa đặt trạng thái thành "Đã tắt". Thứ cuối cùng người dùng nhìn
        // thấy phải là lý do hỏng — họ đang NGHE chứ không nhìn khay hệ thống, nên hộp thoại do
        // _ended hiện; tooltip chỉ là dấu vết.
        if (reason is not null) _status("Lỗi: " + reason);
        _ended(reason);
    }

    public void Stop()
    {
        _cancel?.Cancel();

        // Đợi có giới hạn: engine đang ở trong await mạng thì không nên treo cả UI vì nó.
        try { _running?.Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { /* huỷ giữa chừng là đường thoát bình thường */ }

        Cleanup();
        _status("Đã tắt");
    }

    /// <summary>Trả lại mọi thứ một lần chạy đã mượn. Gọi được nhiều lần, gọi được khi chưa mượn gì.</summary>
    private void Cleanup()
    {
        _running = null;
        _cancel?.Dispose();
        _cancel = null;

        _source?.Dispose();
        _source = null;
        _sink?.Dispose();
        _sink = null;
        _log?.Dispose();
        _log = null;
        _engine = null;
    }

    internal static string NotFound(MMDeviceEnumerator enumerator, DataFlow flow, string key, string match) =>
        $"Không tìm thấy thiết bị nào khớp {key} = \"{match}\".\n\nMáy đang có:\n  "
        + string.Join("\n  ", DeviceLookup.ActiveNames(enumerator, flow))
        + "\n\nApp KHÔNG tự chọn thiết bị khác: đổ bản dịch ra loa ngoài giữa cuộc họp "
        + "là hỏng theo cách tệ nhất.";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (Running) Stop();

        // Engine đã tự dừng mà Finished chưa kịp chạy thì Stop() ở trên không chạy, và nguồn/
        // đích/log vẫn còn treo đó. Cleanup() gọi được cả khi chẳng còn gì để dọn.
        Cleanup();
    }
}
