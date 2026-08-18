using VirtualMicTts.Audio;
using VirtualMicTts.Config;
using VirtualMicTts.Core;
using VirtualMicTts.Input;
using VirtualMicTts.Tts;

namespace VirtualMicTts;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        var settingsPath = SettingsFile.DefaultPath;
        var loaded = SettingsFile.ReadOrCreate(settingsPath);

        if (loaded.FatalError is not null)
        {
            MessageBox.Show(loaded.FatalError, "Virtual Mic TTS — cấu hình không dùng được",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var settings = loaded.Settings;

        using var tts = new SapiTtsEngine();
        try
        {
            tts.SelectVoice(settings.Tts.Voice);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(ex.Message, "Virtual Mic TTS", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        tts.SetRate(settings.Tts.Rate);
        tts.SetVolume(settings.Tts.Volume);

        using var catalog = new WasapiDeviceCatalog();
        var router = new AudioRouter(new MediaFoundationWaveFormatAdapter());
        var sender = new HotkeySender(new Win32SendInputGateway());
        var clipboard = new WindowsClipboardReader();
        var clock = new SystemClock();

        using var tray = new TrayApp(
            tts,
            getSettings: () => settings,
            setSettings: updated => settings = updated,
            reload: () =>
            {
                var again = SettingsFile.ReadOrCreate(settingsPath);
                if (again.FatalError is not null)
                {
                    // Giữ nguyên cấu hình đang chạy — đổi sang cấu hình xấu còn tệ hơn.
                    return;
                }
                settings = again.Settings;
            },
            settingsPath);

        var queue = new SpeechQueue(clipboard, catalog, tts, router, sender, clock, tray, () => settings);
        queue.StateChanged += (_, state) => tray.OnStateChanged(state);
        sender.Blocked += (_, message) => tray.Notify(NotifyLevel.Error, message);

        // BB-1: nếu tiến trình thoát khi tool đang bật, gửi phím tắt lần cuối.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => queue.EmergencyRelease();
        Application.ApplicationExit += (_, _) => queue.EmergencyRelease();

        using var hotkeys = new HotkeyListener();
        hotkeys.Triggered += async (_, _) =>
        {
            // Callback là async void — ném ra ngoài sẽ sập tiến trình. TriggerAsync đã tự bắt
            // lỗi của nó, nhưng đây là tuyến phòng thủ cuối cùng cho bất cứ gì lọt qua được.
            try
            {
                await queue.TriggerAsync();
            }
            catch (Exception ex)
            {
                tray.Notify(NotifyLevel.Error, $"Lỗi không mong đợi khi xử lý phím tắt: {ex.Message}");
            }
        };

        if (!hotkeys.Register(settings.TriggerHotkey))
        {
            MessageBox.Show(
                $"Không đăng ký được phím tắt '{settings.TriggerHotkey}' — ứng dụng khác đang " +
                "chiếm tổ hợp này. Hãy đổi triggerHotkey trong settings.json rồi mở lại app.",
                "Virtual Mic TTS", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        foreach (var warning in loaded.Warnings)
            tray.Notify(NotifyLevel.Warning, warning);

        // Spec §9: giọng đã cấu hình không tồn tại thì phải nói ra, không fallback im lặng.
        if (!string.Equals(tts.SelectedVoice?.Name, settings.Tts.Voice, StringComparison.OrdinalIgnoreCase))
        {
            tray.Notify(NotifyLevel.Warning,
                $"Không tìm thấy giọng '{settings.Tts.Voice}' — đang dùng " +
                $"'{tts.SelectedVoice?.Name}' thay thế.");
        }

        if (tts.SelectedVoice is { } voice &&
            !voice.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            tray.Notify(NotifyLevel.Warning,
                $"Máy không có giọng en-US nào. Đang dùng '{voice.Name}' ({voice.Culture}), " +
                "chất lượng đọc tiếng Anh có thể kém.");
        }

        if (catalog.FindByNameContains(settings.Output.DeviceMatch) is null)
        {
            tray.ShowWarningState($"Chưa thấy '{settings.Output.DeviceMatch}'");
            tray.Notify(NotifyLevel.Error,
                $"Không tìm thấy thiết bị '{settings.Output.DeviceMatch}'. Hãy cài VB-CABLE " +
                "từ vb-audio.com/Cable rồi khởi động lại máy.");
        }

        if (settings.RemoteHotkey.Enabled &&
            settings.RemoteHotkey.Keys.Key == VirtualKey.RightAlt &&
            KeyboardLayoutProbe.CurrentLayoutHasAltGr())
        {
            tray.Notify(NotifyLevel.Warning,
                "Bố cục bàn phím hiện tại dùng AltGr, nên Right Alt có thể bị hiểu thành " +
                "Ctrl+Alt. Nếu tool lắng nghe không phản hồi, hãy đổi sang bố cục US hoặc " +
                "chọn phím khác cho remoteHotkey.keys.");
        }

        tray.Notify(NotifyLevel.Info,
            $"Sẵn sàng. Sao chép text rồi bấm {settings.TriggerHotkey} để đọc.");

        Application.Run();
    }
}
