using VirtualMicTts.Audio;
using VirtualMicTts.Config;
using VirtualMicTts.Core;
using VirtualMicTts.Input;
using VirtualMicTts.Tts;

namespace VirtualMicTts;

internal static class Program
{
    /// <summary>Khoảng "tool đang bật" trong lần kiểm tra phím tắt từ tray menu.</summary>
    private const int TestHotkeyHoldMs = 5000;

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

        using var tts = new WinRtTtsEngine();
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
        tts.ConfigureAutoVoice(settings.Tts.AutoVoice, settings.Tts.VoiceVi, settings.Tts.VoiceEn,
                               settings.Tts.VietnameseThreshold);

        using var catalog = new WasapiDeviceCatalog();
        var router = new AudioRouter(new MediaFoundationWaveFormatAdapter());
        var sender = new HotkeySender(new Win32SendInputGateway());
        var clipboard = new WindowsClipboardReader();
        var clock = new SystemClock();

        // hotkeys/queue/tray tham chiếu vòng lẫn nhau: reload (đóng gói trong tray) cần gọi cả
        // hotkeys và queue, còn queue lại cần tray làm notifier. Khai báo trước, gán sau — cùng
        // idiom với lambda đệ quy (fib = n => ... fib ...). Đến lúc reload() thực sự chạy (người
        // dùng bấm menu, luôn sau khi Main dựng xong toàn bộ) cả ba đã được gán giá trị thật.
        IHotkeyListener hotkeys = null!;
        SpeechQueue queue = null!;
        TrayApp tray = null!;

        tray = new TrayApp(
            tts,
            getSettings: () => settings,
            setSettings: updated => settings = updated,
            reload: () => ReloadSettings(settingsPath, ref settings, tts, hotkeys, queue, tray),
            testRemoteHotkey: () => queue.TestRemoteHotkeyAsync(TestHotkeyHoldMs),
            warnMissingAutoVoices: () => WarnMissingAutoVoices(tray, tts, settings),
            settingsPath);

        try
        {
            queue = new SpeechQueue(clipboard, catalog, tts, router, sender, clock, tray,
                                    new Win32ModifierKeyProbe(), () => settings);
            queue.StateChanged += (_, state) => tray.OnStateChanged(state);
            sender.Blocked += (_, message) => tray.Notify(NotifyLevel.Error, message);

            // BB-1: nếu tiến trình thoát khi tool đang bật, gửi phím tắt lần cuối.
            AppDomain.CurrentDomain.ProcessExit += (_, _) => queue.EmergencyRelease();
            Application.ApplicationExit += (_, _) => queue.EmergencyRelease();

            hotkeys = new HotkeyListener();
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

            // Cảnh báo "không có giọng en" chỉ đúng khi tự chọn giọng đang TẮT. Khi bật, giọng
            // en chỉ là một trong nhiều giọng và SelectedVoice không phải giọng thực sự dùng,
            // nên cảnh báo cũ sẽ nổ oan mỗi lần người dùng đặt voice là giọng tiếng Việt.
            if (!settings.Tts.AutoVoice &&
                tts.SelectedVoice is { } voice &&
                !voice.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                tray.Notify(NotifyLevel.Warning,
                    $"Máy không có giọng en-US nào. Đang dùng '{voice.Name}' ({voice.Culture}), " +
                    "chất lượng đọc tiếng Anh có thể kém.");
            }

            WarnMissingAutoVoices(tray, tts, settings);

            // Sửa lỗi review: FindByNameContains trả về một IAudioOutputDevice còn sống (bọc
            // MMDevice COM) khi tìm thấy thiết bị — đây là trường hợp bình thường lúc khởi động.
            // Bỏ qua không dispose thì rò rỉ handle COM suốt vòng đời tiến trình. Theo quy tắc sở
            // hữu của dự án: ai resolve thiết bị từ catalog thì người đó phải giải phóng nó.
            var startupDevice = catalog.FindByNameContains(settings.Output.DeviceMatch);
            try
            {
                if (startupDevice is null)
                {
                    tray.ShowWarningState($"Chưa thấy '{settings.Output.DeviceMatch}'");
                    tray.Notify(NotifyLevel.Error,
                        $"Không tìm thấy thiết bị '{settings.Output.DeviceMatch}'. Hãy cài VB-CABLE " +
                        "từ vb-audio.com/Cable rồi khởi động lại máy.");
                }
            }
            finally
            {
                startupDevice?.Dispose();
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
        finally
        {
            hotkeys?.Dispose();
            tray.Dispose();
        }
    }

    /// <summary>
    /// Xử lý "Tải lại cấu hình": đọc lại settings.json và áp dụng đầy đủ — giọng/tốc độ/âm
    /// lượng, phím tắt (đăng ký lại nếu đổi HOẶC nếu hiện không có phím tắt nào đang hoạt động,
    /// khôi phục phím cũ nếu phím mới bị ứng dụng khác chiếm), rồi đồng bộ checkbox/tick trên
    /// tray. Không chạy khi đang đọc: SpeechSynthesizer
    /// không thread-safe và SelectVoice/SetRate không được semaphore của WinRtTtsEngine bảo vệ,
    /// nên áp dụng lại giọng/tốc độ giữa lúc đang tổng hợp sẽ đụng đúng race mà việc khóa menu
    /// Giọng/Tốc độ lúc đang đọc đã cố tránh.
    /// </summary>
    private static void ReloadSettings(
        string settingsPath,
        ref AppSettings settings,
        ITtsEngine tts,
        IHotkeyListener hotkeys,
        SpeechQueue queue,
        TrayApp tray)
    {
        if (queue.State == SpeechState.Speaking)
        {
            tray.Notify(NotifyLevel.Warning,
                "Đang đọc dở — hãy đợi đọc xong rồi tải lại cấu hình.");
            return;
        }

        var again = SettingsFile.ReadOrCreate(settingsPath);
        if (again.FatalError is not null)
        {
            tray.Notify(NotifyLevel.Error,
                $"Không tải lại được cấu hình: {again.FatalError} Vẫn dùng cấu hình đang chạy.");
            return;
        }

        foreach (var warning in again.Warnings)
            tray.Notify(NotifyLevel.Warning, warning);

        var previousTrigger = settings.TriggerHotkey;
        settings = again.Settings;

        try
        {
            tts.SelectVoice(settings.Tts.Voice);
        }
        catch (InvalidOperationException ex)
        {
            tray.Notify(NotifyLevel.Error, $"Không đổi được giọng: {ex.Message}");
        }

        tts.SetRate(settings.Tts.Rate);
        tts.SetVolume(settings.Tts.Volume);
        tts.ConfigureAutoVoice(settings.Tts.AutoVoice, settings.Tts.VoiceVi, settings.Tts.VoiceEn,
                               settings.Tts.VietnameseThreshold);

        if (!string.Equals(tts.SelectedVoice?.Name, settings.Tts.Voice, StringComparison.OrdinalIgnoreCase))
        {
            tray.Notify(NotifyLevel.Warning,
                $"Không tìm thấy giọng '{settings.Tts.Voice}' — đang dùng " +
                $"'{tts.SelectedVoice?.Name}' thay thế.");
        }

        // Thử đăng ký lại không chỉ khi tổ hợp đổi, mà cả khi hiện KHÔNG có phím tắt nào đang
        // hoạt động (IsRegistered == false) — trường hợp lần reload trước bị ứng dụng khác
        // chiếm cả phím mới lẫn phím khôi phục. Nếu không có nhánh "|| !hotkeys.IsRegistered"
        // thì khi settings.TriggerHotkey không đổi so với lần trước, khối này bị bỏ qua hoàn
        // toàn và app kẹt không có phím tắt nào cho tới khi khởi động lại — dù người dùng đã
        // đóng ứng dụng đang chiếm tổ hợp và bấm "Tải lại cấu hình" lần nữa.
        if (settings.TriggerHotkey != previousTrigger || !hotkeys.IsRegistered)
        {
            var desired = settings.TriggerHotkey;
            if (hotkeys.Register(desired))
            {
                tray.Notify(NotifyLevel.Info, $"Phím tắt đang dùng: '{desired}'.");
            }
            else
            {
                // Register() đã Unregister() phím cũ (nếu có) trước khi thử phím mới, nên lúc
                // này KHÔNG còn phím tắt nào được đăng ký — thử khôi phục phím trước đó ngay.
                var restored = hotkeys.Register(previousTrigger);

                // Dù restored có thành công hay không, settings vẫn ghi previousTrigger: đây
                // không phải khẳng định nó đang hoạt động, mà là combo sẽ được thử đăng ký lại
                // ở lần "Tải lại cấu hình" kế tiếp — điều kiện !hotkeys.IsRegistered phía trên
                // đảm bảo lần sau chắc chắn thử lại dù settings.TriggerHotkey không đổi.
                settings = settings with { TriggerHotkey = previousTrigger };

                tray.Notify(NotifyLevel.Error,
                    $"Không đăng ký được phím tắt '{desired}' — ứng dụng khác đang chiếm tổ hợp " +
                    "này. " +
                    (restored
                        ? $"Vẫn dùng phím tắt cũ '{previousTrigger}'."
                        : $"Hiện KHÔNG có phím tắt nào đang hoạt động. Hãy giải phóng tổ hợp " +
                          $"'{previousTrigger}' (đóng ứng dụng đang chiếm nó) hoặc đổi " +
                          "triggerHotkey trong settings.json, rồi bấm 'Tải lại cấu hình' lần nữa " +
                          "để thử đăng ký lại — không cần khởi động lại app."));
            }
        }

        WarnMissingAutoVoices(tray, tts, settings);

        tray.SyncCheckboxes();
    }

    /// <summary>
    /// Spec §8: giọng cấu hình cho một ngôn ngữ mà máy không có thì phải nói ra một lần cho mỗi
    /// lần tải lại cấu hình, không phải mỗi câu — Windows chặn balloon liên tiếp và người dùng
    /// sẽ mất luôn cảnh báo thật. Gọi ở cuối <see cref="Main"/>, cuối <see cref="ReloadSettings"/>,
    /// và trong handler tick "Tự chọn giọng theo ngôn ngữ" trên tray — ba nơi duy nhất mà cấu
    /// hình tự chọn giọng có thể đổi.
    /// </summary>
    private static void WarnMissingAutoVoices(TrayApp tray, ITtsEngine tts, AppSettings settings)
    {
        if (!settings.Tts.AutoVoice) return;

        var available = tts.GetVoices();
        bool Missing(string name) =>
            !available.Any(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));

        if (Missing(settings.Tts.VoiceVi))
        {
            tray.Notify(NotifyLevel.Warning,
                $"Chưa có giọng tiếng Việt '{settings.Tts.VoiceVi}'. Cài bằng lệnh " +
                "PowerShell quyền admin: Add-WindowsCapability -Online -Name " +
                "\"Language.TextToSpeech~~~vi-VN~0.0.1.0\". Tạm dùng " +
                $"'{tts.SelectedVoice?.Name}' thay thế.");
        }

        if (Missing(settings.Tts.VoiceEn))
        {
            tray.Notify(NotifyLevel.Warning,
                $"Chưa có giọng tiếng Anh '{settings.Tts.VoiceEn}' — tạm dùng " +
                $"'{tts.SelectedVoice?.Name}' thay thế.");
        }
    }
}
