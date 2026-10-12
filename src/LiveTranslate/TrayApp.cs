using LiveTranslate.Audio;
using LiveTranslate.Config;
using NAudio.CoreAudioApi;

namespace LiveTranslate;

public sealed class TrayApp : IDisposable
{
    private const string Title = "LiveTranslate";

    private readonly string _settingsPath;
    private readonly string _logDirectory;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _toggle;
    private readonly ToolStripMenuItem _captureMenu;
    private readonly ToolStripMenuItem _outputMenu;

    /// <summary>Control ẩn chỉ để marshal lời gọi từ thread engine về thread UI.</summary>
    private readonly Control _marshaller = new();

    private AppSettings _settings;
    private CancellationTokenSource? _cancel;
    private Task? _running;
    private TranscriptLog? _log;
    private CaptureSource? _source;
    private TranslateStreamPlayer? _sink;
    private TranslateEngine? _engine;
    private bool _disposed;

    public TrayApp(string settingsPath)
    {
        _settingsPath = settingsPath;
        _logDirectory = Path.Combine(Path.GetDirectoryName(settingsPath) ?? ".", "logs");
        _settings = AppSettings.Default;

        // Buộc tạo handle NGAY, trên thread UI. Không có handle thì InvokeRequired trả false
        // và lời gọi từ thread engine sẽ đụng thẳng vào UI.
        _ = _marshaller.Handle;

        _toggle = new ToolStripMenuItem("Bật dịch", null, (_, _) => Toggle());

        _captureMenu = DeviceMenu("Bắt từ", "capture", () => _settings.CaptureDeviceMatch);
        _outputMenu = DeviceMenu("Phát ra", "output", () => _settings.OutputDeviceMatch);

        var menu = new ContextMenuStrip();
        menu.Items.Add(_toggle);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_captureMenu);
        menu.Items.Add(_outputMenu);
        menu.Items.Add(new ToolStripMenuItem("Kiểm tra thiết bị", null, (_, _) => CheckDevices()));
        menu.Items.Add(new ToolStripMenuItem("Mở thư mục log", null, (_, _) => OpenLogs()));
        menu.Items.Add(new ToolStripMenuItem("Tải lại cấu hình", null, (_, _) => Reload()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Thoát", null, (_, _) => Application.Exit()));

        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Visible = true,
            Text = Title,
            ContextMenuStrip = menu,
        };

        Reload();
    }

    private bool Running => _running is { IsCompleted: false };

    /// <summary>
    /// Một submenu liệt kê thiết bị, dựng lại mỗi lần mở.
    /// </summary>
    /// <remarks>
    /// Dựng lại chứ không dựng một lần lúc khởi động: người dùng cắm tai nghe vào giữa cuộc họp
    /// là chuyện thường, và một danh sách đóng băng từ lúc mở app sẽ không có nó.
    ///
    /// Cả hai submenu đều liệt kê thiết bị PHÁT. Nghe ngược đời với "Bắt từ", nhưng đúng: ta bắt
    /// loopback, tức là bắt cái đang được phát ra một endpoint — xem đặc tả mục 3.1.
    /// </remarks>
    private ToolStripMenuItem DeviceMenu(string title, string section, Func<string> current)
    {
        var parent = new ToolStripMenuItem(title);

        // Phải có sẵn một mục thì WinForms mới vẽ mũi tên và mới bắn DropDownOpening.
        parent.DropDownItems.Add(new ToolStripMenuItem("…") { Enabled = false });
        parent.DropDownOpening += (_, _) => FillDeviceMenu(parent, section, current());

        return parent;
    }

    private void FillDeviceMenu(ToolStripMenuItem parent, string section, string current)
    {
        parent.DropDownItems.Clear();

        using var enumerator = new MMDeviceEnumerator();
        foreach (var name in DeviceLookup.ActiveNames(enumerator, DataFlow.Render))
        {
            parent.DropDownItems.Add(new ToolStripMenuItem(name, null, (_, _) => PickDevice(section, name))
            {
                // So bằng Contains chứ không bằng nhau: deviceMatch là CHUỖI CON, đúng luật của
                // DeviceMatcher. "Headphones" phải tích được ở "Headphones (AB13X USB Audio)".
                Checked = name.Contains(current, StringComparison.OrdinalIgnoreCase),
            });
        }

        if (parent.DropDownItems.Count == 0)
            parent.DropDownItems.Add(new ToolStripMenuItem("(không có thiết bị nào)") { Enabled = false });
    }

    private void PickDevice(string section, string deviceName)
    {
        if (Running)
        {
            Warn("Đang dịch dở. Tắt dịch trước rồi mới đổi thiết bị.");
            return;
        }

        string patched;
        try
        {
            patched = SettingsWriter.PatchDeviceMatch(File.ReadAllText(_settingsPath), section, deviceName);

            // Thử nạp TRƯỚC khi ghi. Nạp là nơi luật chạy — hai deviceMatch trùng nhau chẳng hạn.
            // Ghi trước rồi mới biết bị từ chối thì file trên đĩa và cấu hình trong bộ nhớ lệch
            // nhau, và lần khởi động sau app không bật được mà không rõ vì sao.
            _ = SettingsLoader.FromJson(patched);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Warn($"Không đổi được thiết bị, giữ nguyên cấu hình cũ.\n\n{ex.Message}");
            return;
        }

        try
        {
            File.WriteAllText(_settingsPath, patched);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn($"Không ghi được settings.json.\n\n{ex.Message}");
            return;
        }

        Reload();
    }

    private void Toggle()
    {
        if (Running) Stop();
        else Start();
    }

    private void Start()
    {
        // Lần chạy trước có thể đã TỰ chết (TranslateEngine.Fail: hết quota, hoặc nối lại thất
        // bại đủ số lần) mà Finished chưa kịp chạy: Running thành false ngay khi Task hoàn tất,
        // còn Finished phải đi vòng qua thread UI. Bấm nút đúng trong khoảng hở đó mà không dọn
        // trước thì hai MMDevice, file log và CancellationTokenSource của lần cũ bị ghi đè mất
        // tham chiếu — không ai dispose chúng nữa cho tới khi tắt app.
        Cleanup();
        _toggle.Text = "Bật dịch";

        var error = SettingsValidator.ValidateBeforeStart(_settings);
        if (error is not null)
        {
            Warn(error);
            return;
        }

        using var enumerator = new MMDeviceEnumerator();

        var captureDevice = DeviceLookup.Find(enumerator, DataFlow.Render, _settings.CaptureDeviceMatch);
        if (captureDevice is null)
        {
            Warn(NotFound(enumerator, "capture.deviceMatch", _settings.CaptureDeviceMatch));
            return;
        }

        var outputDevice = DeviceLookup.Find(enumerator, DataFlow.Render, _settings.OutputDeviceMatch);
        if (outputDevice is null)
        {
            captureDevice.Dispose();
            Warn(NotFound(enumerator, "output.deviceMatch", _settings.OutputDeviceMatch));
            return;
        }

        // Task 5 kiểm hai CHUỖI khớp. Đây là phép kiểm thật: hai chuỗi khác nhau vẫn có thể
        // phân giải về cùng một thiết bị, và khi đó bản dịch tự quay vào đầu vào thành vòng lặp.
        if (string.Equals(captureDevice.FriendlyName, outputDevice.FriendlyName, StringComparison.Ordinal))
        {
            var name = captureDevice.FriendlyName;
            captureDevice.Dispose();
            outputDevice.Dispose();
            Warn($"Cả hai chuỗi khớp đều trỏ về \"{name}\".\n\n"
                 + "Bản dịch sẽ bị bắt lại rồi dịch tiếp, thành vòng lặp vô hạn. "
                 + "Sửa capture.deviceMatch hoặc output.deviceMatch trong settings.json.");
            return;
        }

        try
        {
            _source = new CaptureSource(captureDevice, loopback: true);
            _sink = new TranslateStreamPlayer(outputDevice);
            _log = TranscriptLog.Create(_logDirectory, DateTime.Now);

            // Giữ engine lại chứ không để nó là biến cục bộ: Finished phải đọc được
            // FailureReason để biết engine tự chết vì lý do gì.
            _engine = new TranslateEngine(_settings, _source, _sink, _log, SetStatus);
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
            Warn($"Không mở được thiết bị âm thanh.\n\n{ex.Message}");
            return;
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

        _toggle.Text = "Tắt dịch";
        SetStatus("Đang dịch");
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

        // Sau Stop(), vì Stop() vừa đặt lại nhãn và trạng thái thành "Đã tắt". Thứ cuối cùng
        // người dùng nhìn thấy phải là lý do hỏng — họ đang NGHE chứ không nhìn khay hệ thống,
        // nên nếu chỉ đổi tooltip thì coi như không báo gì.
        if (reason is not null)
        {
            SetStatus("Lỗi: " + reason);
            Warn($"Dịch đã dừng.\n\n{reason}");
        }
    }

    private void Stop()
    {
        _cancel?.Cancel();

        // Đợi có giới hạn: engine đang ở trong await mạng thì không nên treo cả UI vì nó.
        try { _running?.Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { /* huỷ giữa chừng là đường thoát bình thường */ }

        Cleanup();

        _toggle.Text = "Bật dịch";
        SetStatus("Đã tắt");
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

    private void Reload()
    {
        if (Running)
        {
            Warn("Đang dịch dở. Tắt dịch trước rồi mới tải lại cấu hình.");
            return;
        }

        try
        {
            _settings = SettingsLoader.Load(_settingsPath);
            SetStatus("Đã tải lại cấu hình");
        }
        catch (InvalidOperationException ex)
        {
            // Giữ nguyên cấu hình đang chạy được thay vì rơi về mặc định: mặc định có thể
            // trỏ sai thiết bị của máy này.
            Warn($"Không tải được cấu hình, giữ nguyên cấu hình cũ.\n\n{ex.Message}");
        }
    }

    private void CheckDevices()
    {
        if (Running)
        {
            // Phép đo mở một client loopback THỨ HAI trên đúng endpoint mà CaptureSource đang
            // giữ, và nó khoá thread UI 8 giây. Đang dịch thì không được đụng vào.
            Warn("Đang dịch dở. Tắt dịch trước rồi mới kiểm tra thiết bị.");
            return;
        }

        using var enumerator = new MMDeviceEnumerator();
        var device = DeviceLookup.Find(enumerator, DataFlow.Render, _settings.CaptureDeviceMatch);

        if (device is null)
        {
            Warn(NotFound(enumerator, "capture.deviceMatch", _settings.CaptureDeviceMatch));
            return;
        }

        var result = DeviceProbe.Measure(device, TimeSpan.FromSeconds(8));
        device.Dispose();

        MessageBox.Show(
            $"Thiết bị     : {result.DeviceName}\n"
            + $"Định dạng    : {result.Format}\n"
            + $"Byte bắt được: {result.Bytes:N0} trong 8 giây\n"
            + $"Biên độ đỉnh : {result.Peak:N4}\n\n"
            + "Byte bằng 0 nghĩa là không có dữ liệu nào vào — sai thiết bị.\n"
            + "Byte lớn mà biên độ 0,0000 nghĩa là có dòng chảy nhưng đang im lặng.",
            Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OpenLogs()
    {
        Directory.CreateDirectory(_logDirectory);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = _logDirectory,
            UseShellExecute = true,
        });
    }

    private static string NotFound(MMDeviceEnumerator enumerator, string key, string match) =>
        $"Không tìm thấy thiết bị nào khớp {key} = \"{match}\".\n\nMáy đang có:\n  "
        + string.Join("\n  ", DeviceLookup.ActiveNames(enumerator, DataFlow.Render))
        + "\n\nApp KHÔNG tự chọn thiết bị khác: đổ bản dịch ra loa ngoài giữa cuộc họp "
        + "là hỏng theo cách tệ nhất.";

    private void SetStatus(string text)
    {
        // Gọi được từ thread của engine, mà NotifyIcon.Text chỉ đụng được từ thread UI.
        // NotifyIcon không phải Control nên tự nó không marshal được — _marshaller là cách
        // chuẩn của WinForms để đưa lời gọi về đúng thread.
        if (_marshaller.InvokeRequired)
        {
            _marshaller.BeginInvoke(() => SetStatus(text));
            return;
        }

        // NotifyIcon.Text giới hạn 63 ký tự; dài hơn là ném ArgumentException.
        var full = $"{Title} — {text}";
        _icon.Text = full.Length <= 63 ? full : full[..63];
    }

    private void Warn(string message) =>
        MessageBox.Show(message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (Running) Stop();

        // Engine đã tự dừng mà Finished chưa kịp chạy thì Stop() ở trên không chạy, và nguồn/
        // đích/log vẫn còn treo đó. Cleanup() gọi được cả khi chẳng còn gì để dọn.
        Cleanup();

        _icon.Visible = false;
        _icon.Dispose();
        _marshaller.Dispose();
    }
}
