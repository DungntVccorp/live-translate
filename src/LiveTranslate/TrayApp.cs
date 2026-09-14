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

    /// <summary>Control ẩn chỉ để marshal lời gọi từ thread engine về thread UI.</summary>
    private readonly Control _marshaller = new();

    private AppSettings _settings;
    private CancellationTokenSource? _cancel;
    private Task? _running;
    private TranscriptLog? _log;
    private LoopbackSource? _source;
    private TranslateStreamPlayer? _sink;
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

        var menu = new ContextMenuStrip();
        menu.Items.Add(_toggle);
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
    }

    private bool Running => _running is { IsCompleted: false };

    private void Toggle()
    {
        if (Running) Stop();
        else Start();
    }

    private void Start()
    {
        var error = SettingsValidator.ValidateBeforeStart(_settings);
        if (error is not null)
        {
            Warn(error);
            return;
        }

        using var enumerator = new MMDeviceEnumerator();

        var captureDevice = DeviceLookup.FindRender(enumerator, _settings.CaptureDeviceMatch);
        if (captureDevice is null)
        {
            Warn(NotFound(enumerator, "capture.deviceMatch", _settings.CaptureDeviceMatch));
            return;
        }

        var outputDevice = DeviceLookup.FindRender(enumerator, _settings.OutputDeviceMatch);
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

        _source = new LoopbackSource(captureDevice);
        _sink = new TranslateStreamPlayer(outputDevice);
        _log = TranscriptLog.Create(_logDirectory, DateTime.Now);

        var engine = new TranslateEngine(_settings, _source, _sink, _log, SetStatus);
        _cancel = new CancellationTokenSource();
        _running = engine.RunAsync(_cancel.Token);

        _toggle.Text = "Tắt dịch";
        SetStatus("Đang dịch");
    }

    private void Stop()
    {
        _cancel?.Cancel();

        // Đợi có giới hạn: engine đang ở trong await mạng thì không nên treo cả UI vì nó.
        try { _running?.Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { /* huỷ giữa chừng là đường thoát bình thường */ }

        _running = null;
        _cancel?.Dispose();
        _cancel = null;

        _source?.Dispose();
        _source = null;
        _sink?.Dispose();
        _sink = null;
        _log?.Dispose();
        _log = null;

        _toggle.Text = "Bật dịch";
        SetStatus("Đã tắt");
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
        using var enumerator = new MMDeviceEnumerator();
        var device = DeviceLookup.FindRender(enumerator, _settings.CaptureDeviceMatch);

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
        + string.Join("\n  ", DeviceLookup.ActiveRenderNames(enumerator))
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
        _icon.Visible = false;
        _icon.Dispose();
        _marshaller.Dispose();
    }
}
