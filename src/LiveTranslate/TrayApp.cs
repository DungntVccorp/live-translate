using LiveTranslate.Audio;
using LiveTranslate.Config;
using LiveTranslate.Input;
using NAudio.CoreAudioApi;

namespace LiveTranslate;

public sealed class TrayApp : IDisposable
{
    private const string Title = "LiveTranslate";

    private readonly string _settingsPath;
    private readonly string _logDirectory;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _listenToggle;
    private readonly ToolStripMenuItem _speakToggle;

    /// <summary>Control ẩn chỉ để marshal lời gọi từ thread engine về thread UI.</summary>
    private readonly Control _marshaller = new();

    private readonly TranslationRun _listen;
    private readonly TranslationRun _speak;

    private AppSettings _settings;
    private string _listenStatus = "Đã tắt";
    private string _speakStatus = "chưa cấu hình";
    private bool _disposed;

    public TrayApp(string settingsPath)
    {
        _settingsPath = settingsPath;
        _logDirectory = Path.Combine(Path.GetDirectoryName(settingsPath) ?? ".", "logs");
        _settings = AppSettings.Default;

        // Buộc tạo handle NGAY, trên thread UI. Không có handle thì InvokeRequired trả false
        // và lời gọi từ thread engine sẽ đụng thẳng vào UI.
        _ = _marshaller.Handle;

        _listen = new TranslationRun("nghe", "", loopback: true, _logDirectory, _marshaller,
                                     text => SetStatus(listen: true, text),
                                     reason => Ended(listen: true, reason));
        _speak = new TranslationRun("noi", "speak.", loopback: false, _logDirectory, _marshaller,
                                    text => SetStatus(listen: false, text),
                                    reason => Ended(listen: false, reason));

        _listenToggle = new ToolStripMenuItem("Bật dịch nghe", null, (_, _) => ToggleListen());
        _speakToggle = new ToolStripMenuItem("Bật dịch nói", null, (_, _) => ToggleSpeak());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_listenToggle);
        menu.Items.Add(DeviceMenu("Bắt từ", DataFlow.Render, "capture", () => _settings.CaptureDeviceMatch, _listen));
        menu.Items.Add(DeviceMenu("Phát ra", DataFlow.Render, "output", () => _settings.OutputDeviceMatch, _listen));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_speakToggle);
        // Hai submenu này luôn bật kể cả khi chưa có mục speak: chọn mic ở đây chính là cách
        // nhanh nhất để TẠO mục speak (SettingsWriter tạo mục lồng khi chưa có).
        menu.Items.Add(DeviceMenu("Mic", DataFlow.Capture, "speak.capture",
                                  () => _settings.Speak?.CaptureDeviceMatch ?? "", _speak));
        menu.Items.Add(DeviceMenu("Phát vào", DataFlow.Render, "speak.output",
                                  () => _settings.Speak?.OutputDeviceMatch ?? "", _speak));
        menu.Items.Add(new ToolStripSeparator());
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
        UpdateToggles();
    }

    /// <summary>
    /// Một submenu liệt kê thiết bị, dựng lại mỗi lần mở.
    /// </summary>
    /// <remarks>
    /// Dựng lại chứ không dựng một lần lúc khởi động: người dùng cắm tai nghe vào giữa cuộc họp
    /// là chuyện thường, và một danh sách đóng băng từ lúc mở app sẽ không có nó.
    ///
    /// "Bắt từ" liệt kê thiết bị PHÁT. Nghe ngược đời, nhưng đúng: chiều nghe bắt loopback, tức là
    /// bắt cái đang được phát ra một endpoint — xem đặc tả v1 mục 3.1. "Mic" thì liệt kê thiết bị THU.
    /// </remarks>
    private ToolStripMenuItem DeviceMenu(string title, DataFlow flow, string section,
                                         Func<string> current, TranslationRun owner)
    {
        var parent = new ToolStripMenuItem(title);

        // Phải có sẵn một mục thì WinForms mới vẽ mũi tên và mới bắn DropDownOpening.
        parent.DropDownItems.Add(new ToolStripMenuItem("…") { Enabled = false });
        parent.DropDownOpening += (_, _) => FillDeviceMenu(parent, flow, section, current(), owner);

        return parent;
    }

    private void FillDeviceMenu(ToolStripMenuItem parent, DataFlow flow, string section,
                                string current, TranslationRun owner)
    {
        parent.DropDownItems.Clear();

        using var enumerator = new MMDeviceEnumerator();
        foreach (var name in DeviceLookup.ActiveNames(enumerator, flow))
        {
            parent.DropDownItems.Add(new ToolStripMenuItem(name, null, (_, _) => PickDevice(owner, section, name))
            {
                // So bằng Contains chứ không bằng nhau: deviceMatch là CHUỖI CON, đúng luật của
                // DeviceMatcher. "Headphones" phải tích được ở "Headphones (AB13X USB Audio)".
                // Chuỗi rỗng (chưa chọn mic) thì Contains đúng với mọi tên — không tích gì cả.
                Checked = current.Length > 0 && name.Contains(current, StringComparison.OrdinalIgnoreCase),
            });
        }

        if (parent.DropDownItems.Count == 0)
            parent.DropDownItems.Add(new ToolStripMenuItem("(không có thiết bị nào)") { Enabled = false });
    }

    private void PickDevice(TranslationRun owner, string section, string deviceName)
    {
        // Chỉ chặn khi CHÍNH chiều này đang chạy; đổi mic chiều nói lúc chiều nghe đang dịch là hợp lệ.
        if (owner.Running)
        {
            Warn("Chiều này đang dịch dở. Tắt nó trước rồi mới đổi thiết bị.");
            return;
        }

        string patched;
        AppSettings loaded;
        try
        {
            patched = SettingsWriter.PatchDeviceMatch(File.ReadAllText(_settingsPath), section, deviceName);

            // Thử nạp TRƯỚC khi ghi. Nạp là nơi luật chạy — hai deviceMatch trùng nhau chẳng hạn.
            // Ghi trước rồi mới biết bị từ chối thì file trên đĩa và cấu hình trong bộ nhớ lệch
            // nhau, và lần khởi động sau app không bật được mà không rõ vì sao.
            loaded = SettingsLoader.FromJson(patched);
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

        // Gán thẳng chứ không gọi Reload(): Reload từ chối khi một trong hai chiều đang chạy, mà
        // đổi thiết bị của chiều đang TẮT trong lúc chiều kia chạy là hợp lệ. Chiều đang chạy vẫn
        // giữ bản cấu hình nó nhận lúc bật.
        _settings = loaded;
        if (!_speak.Running) SetStatus(listen: false, SpeakIdleStatus());
        UpdateToggles();
    }

    private void ToggleListen()
    {
        string? error = null;
        if (_listen.Running) _listen.Stop();
        else error = SettingsValidator.ValidateBeforeStart(_settings) ?? _listen.Start(_settings);

        UpdateToggles();
        if (error is not null) Warn(error);
    }

    private void ToggleSpeak()
    {
        string? error = null;
        if (_speak.Running)
        {
            _speak.Stop();
        }
        else if (_settings.Speak is { } sp)
        {
            var key = sp.PushToTalkKey;
            error = SettingsValidator.ValidateBeforeStart(_settings)
                    ?? _speak.Start(sp.ApplyTo(_settings), () => KeyState.IsDown(key), sp.PushToTalkTailMs);
        }

        UpdateToggles();
        // Mic của app họp có thể đã trỏ sẵn Hi-Fi Cable Output: không bật được = vẫn đang câm.
        if (error is not null)
            Warn($"{error}\n\nNếu app họp đang dùng mic Hi-Fi Cable Output, bạn đang bị câm — đổi về mic thật.");
    }

    private void UpdateToggles()
    {
        _listenToggle.Text = _listen.Running ? "Tắt dịch nghe" : "Bật dịch nghe";

        var sp = _settings.Speak;
        _speakToggle.Text = _speak.Running ? "Tắt dịch nói"
                          : sp is null ? "Bật dịch nói (chưa cấu hình)"
                          : $"Bật dịch nói (giữ {sp.PushToTalkKey})";

        // Đang chạy thì luôn tắt được, kể cả khi cấu hình vừa nạp lại không còn mục speak.
        _speakToggle.Enabled = _speak.Running || sp is not null;
    }

    /// <summary>Một chiều TỰ dừng. Luôn chạy trên thread UI.</summary>
    private void Ended(bool listen, string? reason)
    {
        UpdateToggles();
        if (reason is null) return;

        // Chiều nói dừng = người dùng câm trong cuộc họp: app họp chỉ nghe Hi-Fi Cable Output, giờ là
        // im lặng, và không có đường vòng. Phải nói thẳng việc cần làm.
        Warn(listen
            ? $"Dịch nghe đã dừng.\n\n{reason}"
            : $"Dịch nói đã dừng.\n\n{reason}\n\n"
              + "Bạn đang bị câm trong cuộc họp — đổi mic của app họp về mic thật.");
    }

    private void Reload()
    {
        if (_listen.Running || _speak.Running)
        {
            Warn("Đang dịch dở. Tắt cả hai chiều rồi mới tải lại cấu hình.");
            return;
        }

        try
        {
            _settings = SettingsLoader.Load(_settingsPath);
        }
        catch (InvalidOperationException ex)
        {
            // Giữ nguyên cấu hình đang chạy được thay vì rơi về mặc định: mặc định có thể
            // trỏ sai thiết bị của máy này.
            Warn($"Không tải được cấu hình, giữ nguyên cấu hình cũ.\n\n{ex.Message}");
            return;
        }

        // Không còn dòng "Đã tải lại cấu hình": tooltip giờ chở trạng thái của CẢ HAI chiều trong
        // 63 ký tự. Cả hai đều đang tắt (đã kiểm ở trên), nên đặt lại cả hai.
        SetStatus(listen: true, "Đã tắt");
        SetStatus(listen: false, SpeakIdleStatus());
        UpdateToggles();
    }

    private string SpeakIdleStatus() => _settings.Speak is null ? "chưa cấu hình" : "Đã tắt";

    private void CheckDevices()
    {
        if (_listen.Running)
        {
            // Phép đo mở một client loopback THỨ HAI trên đúng endpoint mà CaptureSource đang
            // giữ, và nó khoá thread UI 8 giây. Đang dịch thì không được đụng vào.
            Warn("Đang dịch dở. Tắt dịch nghe trước rồi mới kiểm tra thiết bị.");
            return;
        }

        using var enumerator = new MMDeviceEnumerator();
        var device = DeviceLookup.Find(enumerator, DataFlow.Render, _settings.CaptureDeviceMatch);

        if (device is null)
        {
            Warn(TranslationRun.NotFound(enumerator, DataFlow.Render, "capture.deviceMatch", _settings.CaptureDeviceMatch));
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

    private void SetStatus(bool listen, string text)
    {
        // Gọi được từ thread của engine, mà NotifyIcon.Text chỉ đụng được từ thread UI.
        // NotifyIcon không phải Control nên tự nó không marshal được — _marshaller là cách
        // chuẩn của WinForms để đưa lời gọi về đúng thread.
        if (_marshaller.InvokeRequired)
        {
            _marshaller.BeginInvoke(() => SetStatus(listen, text));
            return;
        }

        if (listen) _listenStatus = text;
        else _speakStatus = text;

        // NotifyIcon.Text giới hạn 63 ký tự; dài hơn là ném ArgumentException. Lỗi dài bị cắt ở
        // đây nhưng vẫn đầy đủ trong hộp thoại.
        var full = $"{Title} — Nghe: {_listenStatus} · Nói: {_speakStatus}";
        _icon.Text = full.Length <= 63 ? full : full[..63];
    }

    private void Warn(string message) =>
        MessageBox.Show(message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Mỗi chiều tự dừng và tự dọn, kể cả khi engine đã tự chết mà Finished chưa kịp chạy.
        // Phải trước _icon.Dispose(): Stop() đặt trạng thái, và trạng thái ghi vào _icon.
        _listen.Dispose();
        _speak.Dispose();

        _icon.Visible = false;
        _icon.Dispose();
        _marshaller.Dispose();
    }
}
