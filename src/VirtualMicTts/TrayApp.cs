using System.Drawing;
using VirtualMicTts.Config;
using VirtualMicTts.Core;
using VirtualMicTts.Tts;

namespace VirtualMicTts;

/// <summary>
/// Icon khay hệ thống, menu, và kênh balloon. Không có cửa sổ chính.
/// Icon đổi màu khi đang đọc — lúc đó tool lắng nghe đang bật, người dùng cần thấy ngay.
/// </summary>
public sealed class TrayApp : IUserNotifier, IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _voiceMenu;
    private readonly ToolStripMenuItem _rateMenu;
    private readonly ToolStripMenuItem _monitorItem;
    private readonly ToolStripMenuItem _remoteItem;
    private readonly ToolStripMenuItem _testHotkeyItem;
    private readonly ToolStripMenuItem _autoVoiceItem;

    private readonly ITtsEngine _tts;
    private readonly Func<AppSettings> _getSettings;
    private readonly Action<AppSettings> _setSettings;
    private readonly Action _reload;
    private readonly Func<Task> _testRemoteHotkey;
    private readonly Action _warnMissingAutoVoices;
    private readonly string _settingsPath;

    private readonly Icon _idleIcon;
    private readonly Icon _speakingIcon;
    private readonly Icon _warningIcon;

    public TrayApp(ITtsEngine tts, Func<AppSettings> getSettings, Action<AppSettings> setSettings,
                   Action reload, Func<Task> testRemoteHotkey, Action warnMissingAutoVoices,
                   string settingsPath)
    {
        _tts = tts;
        _getSettings = getSettings;
        _setSettings = setSettings;
        _reload = reload;
        _testRemoteHotkey = testRemoteHotkey;
        _warnMissingAutoVoices = warnMissingAutoVoices;
        _settingsPath = settingsPath;

        _idleIcon = CreateDotIcon(Color.FromArgb(0x3C, 0xB3, 0x71));
        _speakingIcon = CreateDotIcon(Color.FromArgb(0xE0, 0x4A, 0x4A));
        _warningIcon = CreateDotIcon(Color.FromArgb(0xE0, 0xA0, 0x30));

        _statusItem = new ToolStripMenuItem("● Sẵn sàng") { Enabled = false };
        _voiceMenu = new ToolStripMenuItem("Giọng");
        _rateMenu = new ToolStripMenuItem("Tốc độ");
        _monitorItem = new ToolStripMenuItem("Nghe lại qua tai nghe") { CheckOnClick = true };
        _remoteItem = new ToolStripMenuItem("Gửi phím tắt ra ngoài") { CheckOnClick = true };
        _autoVoiceItem = new ToolStripMenuItem("Tự chọn giọng theo ngôn ngữ") { CheckOnClick = true };

        _monitorItem.Click += (_, _) =>
        {
            var s = _getSettings();
            _setSettings(s with
            {
                Output = s.Output with
                {
                    Monitor = s.Output.Monitor with { Enabled = _monitorItem.Checked },
                },
            });
        };

        _remoteItem.Click += (_, _) =>
        {
            var s = _getSettings();
            _setSettings(s with
            {
                RemoteHotkey = s.RemoteHotkey with { Enabled = _remoteItem.Checked },
            });
        };

        _autoVoiceItem.Click += (_, _) =>
        {
            var s = _getSettings();
            var updated = s with { Tts = s.Tts with { AutoVoice = _autoVoiceItem.Checked } };
            _setSettings(updated);
            // Gọi engine trực tiếp, KHÔNG gọi _reload(): _reload đọc lại settings.json từ đĩa
            // nên sẽ ném đi đúng thay đổi vừa đặt trong bộ nhớ. Hai checkbox có sẵn
            // (_monitorItem, _remoteItem) không cần bước này vì SpeechQueue đọc AppSettings
            // sống mỗi lần; còn engine thì cache nên phải nói lại cho nó.
            _tts.ConfigureAutoVoice(updated.Tts.AutoVoice, updated.Tts.VoiceVi, updated.Tts.VoiceEn,
                                    updated.Tts.VietnameseThreshold);
            // Tick checkbox này là một thay đổi cấu hình y như "Tải lại cấu hình" — nếu người
            // dùng vừa bật tự chọn giọng mà máy thiếu giọng vi/en đã cấu hình, phải báo ngay,
            // không đợi tới lần đọc đầu tiên rồi mới lộ ra.
            _warnMissingAutoVoices();
        };

        var openSettings = new ToolStripMenuItem("Mở settings.json");
        openSettings.Click += (_, _) => OpenSettingsFile();

        var reloadItem = new ToolStripMenuItem("Tải lại cấu hình");
        reloadItem.Click += (_, _) => _reload();

        _testHotkeyItem = new ToolStripMenuItem("Kiểm tra phím tắt (bật, chờ 5s, tắt)");
        _testHotkeyItem.Click += async (_, _) =>
        {
            // async void của event handler: ném ra ngoài sẽ sập tiến trình, nên phải tự bắt.
            try
            {
                await _testRemoteHotkey();
            }
            catch (Exception ex)
            {
                Notify(NotifyLevel.Error, $"Lỗi khi kiểm tra phím tắt: {ex.Message}");
            }
        };

        var exitItem = new ToolStripMenuItem("Thoát");
        exitItem.Click += (_, _) => Application.Exit();

        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[]
        {
            _statusItem,
            new ToolStripSeparator(),
            _autoVoiceItem,
            _voiceMenu,
            _rateMenu,
            new ToolStripSeparator(),
            _monitorItem,
            _remoteItem,
            new ToolStripSeparator(),
            openSettings,
            reloadItem,
            _testHotkeyItem,
            exitItem,
        });

        _icon = new NotifyIcon
        {
            Icon = _idleIcon,
            Text = "Virtual Mic TTS",
            Visible = true,
            ContextMenuStrip = menu,
        };

        RebuildVoiceMenu();
        RebuildRateMenu();
        SyncCheckboxes();
    }

    public void OnStateChanged(SpeechState state)
    {
        if (state == SpeechState.Speaking)
        {
            _statusItem.Text = "▶ Đang đọc…";
            _icon.Icon = _speakingIcon;
            _icon.Text = "Virtual Mic TTS — đang đọc";

            // Sửa lỗi review: SpeechSynthesizer không thread-safe và SelectVoice/SetRate không
            // được bảo vệ bởi semaphore của WinRtTtsEngine. Đọc đang chạy trên thread pool
            // (Task.Run trong SynthesizeAsync) trong khi thread UI vẫn rảnh để nhận click menu,
            // nên phải khóa hai menu này lại trong lúc đọc để tránh sửa giọng/tốc độ giữa chừng
            // làm hỏng lần tổng hợp đang diễn ra. Đổi giọng giữa câu cũng vô nghĩa — câu kế tiếp
            // sẽ dùng giá trị mới.
            _voiceMenu.Enabled = false;
            _rateMenu.Enabled = false;

            // ConfigureAutoVoice chạm vào engine y như SelectVoice, nên khoá cùng lúc với
            // _voiceMenu/_rateMenu ở trên.
            _autoVoiceItem.Enabled = false;

            // Cùng lý do: một phiên đang chiếm _cts, bấm test lúc này chỉ bị bỏ qua im lặng.
            _testHotkeyItem.Enabled = false;
        }
        else
        {
            _statusItem.Text = "● Sẵn sàng";
            _icon.Icon = _idleIcon;
            _icon.Text = "Virtual Mic TTS";

            _voiceMenu.Enabled = true;
            _rateMenu.Enabled = true;
            _autoVoiceItem.Enabled = true;
            _testHotkeyItem.Enabled = true;
        }
    }

    public void ShowWarningState(string reason)
    {
        _statusItem.Text = "⚠ " + reason;
        _icon.Icon = _warningIcon;
    }

    public void Notify(NotifyLevel level, string message)
    {
        var icon = level switch
        {
            NotifyLevel.Error => ToolTipIcon.Error,
            NotifyLevel.Warning => ToolTipIcon.Warning,
            _ => ToolTipIcon.Info,
        };

        _icon.ShowBalloonTip(4000, "Virtual Mic TTS", message, icon);
    }

    public void SyncCheckboxes()
    {
        var s = _getSettings();
        _monitorItem.Checked = s.Output.Monitor.Enabled;
        _remoteItem.Checked = s.RemoteHotkey.Enabled;
        _autoVoiceItem.Checked = s.Tts.AutoVoice;
        RebuildVoiceMenu();
        RebuildRateMenu();
    }

    private void RebuildVoiceMenu()
    {
        _voiceMenu.DropDownItems.Clear();
        var selected = _tts.SelectedVoice?.Name;

        foreach (var voice in _tts.GetVoices())
        {
            var item = new ToolStripMenuItem($"{voice.Name} ({voice.Culture})")
            {
                Checked = string.Equals(voice.Name, selected, StringComparison.OrdinalIgnoreCase),
            };
            var name = voice.Name;
            item.Click += (_, _) =>
            {
                _tts.SelectVoice(name);
                var s = _getSettings();
                // Chọn tay nghĩa là muốn tay: tự bỏ tick "Tự chọn giọng theo ngôn ngữ", nếu
                // không người dùng chọn giọng rồi thấy app vẫn đọc bằng giọng khác.
                var updated = s with { Tts = s.Tts with { Voice = name, AutoVoice = false } };
                _setSettings(updated);
                _tts.ConfigureAutoVoice(false, updated.Tts.VoiceVi, updated.Tts.VoiceEn,
                                        updated.Tts.VietnameseThreshold);
                // SyncCheckboxes gọi RebuildVoiceMenu bên trong nó, nên câu này thay cho lời
                // gọi RebuildVoiceMenu() cũ chứ không phải thêm vào.
                SyncCheckboxes();
            };
            _voiceMenu.DropDownItems.Add(item);
        }
    }

    private void RebuildRateMenu()
    {
        _rateMenu.DropDownItems.Clear();
        var current = _getSettings().Tts.Rate;

        for (var rate = -5; rate <= 5; rate++)
        {
            var value = rate;
            var item = new ToolStripMenuItem(rate.ToString("+0;-0;0")) { Checked = rate == current };
            item.Click += (_, _) =>
            {
                _tts.SetRate(value);
                var s = _getSettings();
                _setSettings(s with { Tts = s.Tts with { Rate = value } });
                RebuildRateMenu();
            };
            _rateMenu.DropDownItems.Add(item);
        }
    }

    private void OpenSettingsFile()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _settingsPath,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Notify(NotifyLevel.Error, $"Không mở được {_settingsPath}: {ex.Message}");
        }
    }

    private static Icon CreateDotIcon(Color color)
    {
        using var bitmap = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            g.FillEllipse(brush, 2, 2, 12, 12);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _idleIcon.Dispose();
        _speakingIcon.Dispose();
        _warningIcon.Dispose();
    }
}
