using VirtualMicTts.Config;
using VirtualMicTts.Core;
using VirtualMicTts.Input;
using VirtualMicTts.Tests.Fakes;
using Xunit;

namespace VirtualMicTts.Tests;

public class SpeechQueueTests
{
    private static readonly NormalizedText SampleText = new("Hello world.", false);

    private sealed record Harness(
        SpeechQueue Queue,
        ActionLog Log,
        FakeHotkeySender Sender,
        FakeAudioRouter Router,
        FakeClipboardReader Clipboard,
        FakeClock Clock,
        FakeNotifier Notifier);

    private static Harness Build(
        NormalizedText? clipboard = null,
        bool deviceFound = true,
        bool monitorEnabled = false,
        bool remoteEnabled = true,
        Exception? synthesizeThrows = null,
        Exception? playThrows = null,
        TaskCompletionSource? blockSynthesize = null,
        TaskCompletionSource? blockPlay = null,
        IModifierKeyProbe? modifiers = null)
    {
        var log = new ActionLog();
        var primary = deviceFound ? new FakeAudioOutputDevice("CABLE Input") : null;
        var monitorDevice = new FakeAudioOutputDevice("Headphones");

        var defaults = AppSettings.Defaults;
        var settings = defaults with
        {
            Output = defaults.Output with
            {
                Monitor = defaults.Output.Monitor with { Enabled = monitorEnabled, DeviceMatch = "Headphones" },
            },
            RemoteHotkey = defaults.RemoteHotkey with { Enabled = remoteEnabled },
        };

        var clipboardReader = new FakeClipboardReader(clipboard ?? SampleText);
        var router = new FakeAudioRouter(log, playThrows, blockPlay);
        var sender = new FakeHotkeySender(log);
        var clock = new FakeClock(log);
        var notifier = new FakeNotifier();

        var stub = new DeviceCatalogStub(primary, monitorDevice);

        var queue = new SpeechQueue(
            clipboardReader, stub, new FakeTtsEngine(log, synthesizeThrows, blockSynthesize),
            router, sender, clock, notifier,
            modifiers ?? new FakeModifierKeyProbe(), () => settings);

        return new Harness(queue, log, sender, router, clipboardReader, clock, notifier);
    }

    private static Harness BuildWithEmptyClipboard()
    {
        var log = new ActionLog();
        var settings = AppSettings.Defaults;
        var clipboard = new FakeClipboardReader(null);
        var router = new FakeAudioRouter(log);
        var sender = new FakeHotkeySender(log);
        var clock = new FakeClock(log);
        var notifier = new FakeNotifier();
        var stub = new DeviceCatalogStub(new FakeAudioOutputDevice("CABLE Input"),
                                              new FakeAudioOutputDevice("Headphones"));

        var queue = new SpeechQueue(clipboard, stub, new FakeTtsEngine(log), router, sender,
                                    clock, notifier, new FakeModifierKeyProbe(), () => settings);

        return new Harness(queue, log, sender, router, clipboard, clock, notifier);
    }

    /// <summary>Trả "CABLE Input" cho match chứa "CABLE", "Headphones" cho match chứa "Head".</summary>
    private sealed class DeviceCatalogStub : VirtualMicTts.Audio.IAudioDeviceCatalog
    {
        private readonly VirtualMicTts.Audio.IAudioOutputDevice? _primary;
        private readonly VirtualMicTts.Audio.IAudioOutputDevice _monitor;

        public DeviceCatalogStub(VirtualMicTts.Audio.IAudioOutputDevice? primary,
                                      VirtualMicTts.Audio.IAudioOutputDevice monitor)
        {
            _primary = primary;
            _monitor = monitor;
        }

        public VirtualMicTts.Audio.IAudioOutputDevice? FindByNameContains(string? match)
        {
            if (string.IsNullOrWhiteSpace(match)) return null;
            if (match.Contains("CABLE", StringComparison.OrdinalIgnoreCase)) return _primary;
            if (match.Contains("Head", StringComparison.OrdinalIgnoreCase)) return _monitor;
            return null;
        }

        public VirtualMicTts.Audio.IAudioOutputDevice? GetDefaultOutput() => _monitor;
    }

    // ---- Test 1: trình tự đúng --------------------------------------------------

    [Fact]
    public async Task TriggerAsync_DuongHanhPhuc_DungThuTuBayBuoc()
    {
        var h = Build();

        await h.Queue.TriggerAsync();

        Assert.Equal(
            new[] { "synthesize", "delay:400", "press", "delay:150", "play", "delay:250",
                    "stop", "press" },
            h.Log.Entries);
    }

    [Fact]
    public async Task TriggerAsync_DuongHanhPhuc_PressDungHaiLanVoiDungPhim()
    {
        var h = Build();

        await h.Queue.TriggerAsync();

        Assert.Equal(2, h.Sender.Pressed.Count);
        Assert.All(h.Sender.Pressed,
            combo => Assert.Equal(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt), combo));
    }

    [Fact]
    public async Task TriggerAsync_TongHopGiongTruocKhiPress()
    {
        var h = Build();

        await h.Queue.TriggerAsync();

        var entries = h.Log.Entries;
        Assert.True(entries.IndexOf("synthesize") < entries.IndexOf("press"),
            "phải tổng hợp giọng trước khi bật tool, nếu không tool nghe khoảng im lặng");
    }

    // ---- Test 2: engine lỗi -> KHÔNG press lần nào (BB-3) -----------------------

    [Fact]
    public async Task TriggerAsync_EngineNemException_KhongPressLanNao()
    {
        var h = Build(synthesizeThrows: new InvalidOperationException("SAPI loi"));

        await h.Queue.TriggerAsync();

        Assert.Empty(h.Sender.Pressed);
        Assert.DoesNotContain("play", h.Log.Entries);
        Assert.Contains(h.Notifier.Messages, m => m.Level == NotifyLevel.Error);
    }

    // ---- Test 3: router lỗi -> VẪN press đúng 2 lần (BB-1) ----------------------

    [Fact]
    public async Task TriggerAsync_RouterNemException_VanPressDungHaiLan()
    {
        // Test đáng giá nhất trong dự án: bảo vệ BB-1.
        var h = Build(playThrows: new InvalidOperationException("thiet bi bien mat giua luc phat"));

        await h.Queue.TriggerAsync();

        Assert.Equal(2, h.Sender.Pressed.Count);
    }

    [Fact]
    public async Task TriggerAsync_RouterNemException_DungAudioTruocKhiPressLanHai()
    {
        var h = Build(playThrows: new InvalidOperationException("loi"));

        await h.Queue.TriggerAsync();

        var entries = h.Log.Entries;
        Assert.True(entries.LastIndexOf("stop") < entries.LastIndexOf("press"),
            "phải dừng audio trước rồi mới tắt tool");
    }

    // ---- Test 4: hủy giữa chừng ------------------------------------------------

    [Fact]
    public async Task TriggerAsync_HuyGiuaLucPhat_DungRoiPressLanHai()
    {
        var block = new TaskCompletionSource();
        var h = Build(blockPlay: block);

        var running = h.Queue.TriggerAsync();
        await WaitFor(() => h.Log.Entries.Contains("play"));

        await h.Queue.TriggerAsync();   // phanh khẩn cấp
        block.TrySetResult();
        await running;

        Assert.Equal(2, h.Sender.Pressed.Count);
        Assert.Contains("stop", h.Log.Entries);
    }

    // ---- Test 4b: hủy giữa lúc tổng hợp ----------------------------------------

    [Fact]
    public async Task TriggerAsync_HuyGiuaLucTongHop_KhongPressLanNao()
    {
        // Tương tự test "HuyGiuaLucPhat" nhưng chặn sớm hơn — ngay từ bước synthesize. Vì tool
        // chưa bao giờ được bật, không có gì phải tắt (BB-1 ở dạng "đếm chẵn" = 0 là hợp lệ).
        // Hook `blockSynthesize` đã có sẵn trong Build() mà chưa từng được dùng; bổ sung test này
        // để chứng minh đường hủy-sớm không bị bỏ qua — quan trọng vì nếu sai, tool có thể
        // được bật khi chưa có gì để đọc.
        var block = new TaskCompletionSource();
        var h = Build(blockSynthesize: block);

        var running = h.Queue.TriggerAsync();
        await WaitFor(() => h.Log.Entries.Contains("synthesize"));

        await h.Queue.TriggerAsync();   // phanh khẩn cấp
        block.TrySetResult();
        await running;

        Assert.Equal(1, h.Log.CountOf("synthesize"));
        Assert.DoesNotContain("play", h.Log.Entries);
        Assert.Empty(h.Sender.Pressed);
    }

    // ---- Chờ thả phím tắt kích hoạt trước khi gửi phím ra ngoài ----------------

    [Fact]
    public async Task TriggerAsync_ConGiuPhimTat_ChoThaRoiMoiGuiPhim()
    {
        // Bug thật gặp khi chạy: hotkey fire lúc key-down nên tay còn đang giữ Ctrl+Alt của
        // "Ctrl+Alt+S". SendInput bơm phím vào cùng luồng input với bàn phím thật, nên ứng dụng
        // đích nhận Ctrl+Alt+<phím> chứ không phải <phím> trơn và bỏ qua. Lần gửi thứ hai (sau
        // khi đọc xong, tay đã thả từ lâu) mới khớp — người dùng thấy tool bật SAU khi đọc xong.
        var h = Build(modifiers: new FakeModifierKeyProbe(heldForCalls: 3));

        await h.Queue.TriggerAsync();

        // 3 nhịp chờ 20ms rồi khoảng lắng 400ms, tất cả TRƯỚC lần press đầu — không phải sau.
        Assert.Equal(new[] { 20, 20, 20, 400, 150, 250 }, h.Clock.Delays);
        var entries = h.Log.Entries;
        Assert.Equal("delay:400", entries[entries.IndexOf("press") - 1]);
    }

    [Fact]
    public async Task TriggerAsync_KhongGiuPhimTat_KhongChoPhimNhungVanLang()
    {
        var h = Build(modifiers: new FakeModifierKeyProbe(heldForCalls: 0));

        await h.Queue.TriggerAsync();

        // Không có nhịp 20ms nào (không phải chờ thả phím), nhưng khoảng lắng vẫn áp dụng.
        Assert.Equal(new[] { 400, 150, 250 }, h.Clock.Delays);
    }

    [Fact]
    public async Task TriggerAsync_PhimKetCung_HetThoiGianChoVanDocTiep()
    {
        // Phím kẹt cứng (hoặc người dùng cố ý giữ Shift) không được treo vĩnh viễn một lần đọc.
        var probe = new AlwaysHeldModifierKeyProbe();
        var h = Build(modifiers: probe);

        await h.Queue.TriggerAsync();

        Assert.Contains("play", h.Log.Entries);
        Assert.Equal(2, h.Sender.Pressed.Count);
        // Trần 3000ms / nhịp 20ms = 150 nhịp chờ, rồi đi tiếp.
        Assert.Equal(150, h.Clock.Delays.Count(d => d == 20));
    }

    [Fact]
    public async Task TriggerAsync_TuDongLapLaiTrongLucChoThaPhim_KhongHuyPhien()
    {
        // RegisterHotKey bắn WM_HOTKEY lặp lại theo nhịp auto-repeat của bàn phím khi tổ hợp
        // vẫn đang được giữ (~500ms rồi ~30 lần/giây). Vì vòng chờ chỉ chạy trong lúc phím còn
        // được giữ, hai cửa sổ thời gian này trùng khớp nhau: nếu coi lần fire lặp lại là phanh
        // khẩn cấp thì mọi lần giữ phím hơi lâu sẽ tự hủy phiên và người dùng thấy "không có gì
        // xảy ra". Trong lúc chờ thả phím, lần kích hoạt thêm phải bị bỏ qua.
        var h = Build(modifiers: new FakeModifierKeyProbe(heldForCalls: 2));

        await h.Queue.TriggerAsync();   // FakeClock đồng bộ nên chạy trọn phiên
        await h.Queue.TriggerAsync();   // phiên thứ hai, độc lập

        // Cả hai phiên đều hoàn tất bình thường: 2 press mỗi phiên.
        Assert.Equal(4, h.Sender.Pressed.Count);
        Assert.Equal(2, h.Log.CountOf("play"));
    }

    // ---- Test 5, 6: không có gì để phát (BB-2, BB-3) ---------------------------

    [Fact]
    public async Task TriggerAsync_ClipboardRong_KhongTongHop_KhongPress()
    {
        var h = BuildWithEmptyClipboard();

        await h.Queue.TriggerAsync();

        Assert.DoesNotContain("synthesize", h.Log.Entries);
        Assert.DoesNotContain("play", h.Log.Entries);
        Assert.Empty(h.Sender.Pressed);
        Assert.Contains(h.Notifier.Messages, m => m.Level == NotifyLevel.Warning);
    }

    [Fact]
    public async Task TriggerAsync_KhongTimThayThietBiDich_KhongTongHop_KhongPress()
    {
        var h = Build(deviceFound: false);

        await h.Queue.TriggerAsync();

        Assert.DoesNotContain("synthesize", h.Log.Entries);
        Assert.DoesNotContain("play", h.Log.Entries);
        Assert.Empty(h.Sender.Pressed);
        Assert.Contains(h.Notifier.Messages,
            m => m.Level == NotifyLevel.Error && m.Message.Contains("CABLE Input"));
    }

    // ---- Test 7: phanh khẩn cấp không tạo phiên mới ----------------------------

    [Fact]
    public async Task TriggerAsync_KichHoatLanHaiKhiDangDoc_KhongTaoPhienMoi()
    {
        var block = new TaskCompletionSource();
        var h = Build(blockPlay: block);

        var running = h.Queue.TriggerAsync();
        await WaitFor(() => h.Log.Entries.Contains("play"));

        await h.Queue.TriggerAsync();
        block.TrySetResult();
        await running;

        Assert.Equal(1, h.Log.CountOf("synthesize"));
        Assert.Equal(1, h.Log.CountOf("play"));
        Assert.Equal(1, h.Clipboard.ReadCount);
    }

    // ---- Test 8: độ trễ --------------------------------------------------------

    [Fact]
    public async Task TriggerAsync_ChoDungPreVaPostDelay()
    {
        var h = Build();

        await h.Queue.TriggerAsync();

        Assert.Equal(new[] { 400, 150, 250 }, h.Clock.Delays);
    }

    // ---- Test 9: tắt gửi phím tắt ---------------------------------------------

    [Fact]
    public async Task TriggerAsync_RemoteHotkeyTat_VanPhatNhungKhongPress()
    {
        var h = Build(remoteEnabled: false);

        await h.Queue.TriggerAsync();

        Assert.Contains("play", h.Log.Entries);
        Assert.Empty(h.Sender.Pressed);
    }

    // ---- Monitor --------------------------------------------------------------

    [Fact]
    public async Task TriggerAsync_MonitorTat_KhongTruyenThietBiNgheLai()
    {
        var h = Build(monitorEnabled: false);

        await h.Queue.TriggerAsync();

        Assert.Null(h.Router.LastMonitor);
    }

    [Fact]
    public async Task TriggerAsync_MonitorBat_TruyenThietBiNgheLaiVaAmLuong()
    {
        var h = Build(monitorEnabled: true);

        await h.Queue.TriggerAsync();

        Assert.NotNull(h.Router.LastMonitor);
        Assert.Equal(0.6f, h.Router.LastMonitorVolume, 3);
    }

    // ---- Giải phóng thiết bị (quy tắc sở hữu: người resolve phải dispose) ------

    [Fact]
    public async Task TriggerAsync_DuongHanhPhuc_GiaiPhongCaThietBiChinhVaNgheLai()
    {
        var h = Build(monitorEnabled: true);

        await h.Queue.TriggerAsync();

        var primary = Assert.IsType<FakeAudioOutputDevice>(h.Router.LastPrimary);
        var monitor = Assert.IsType<FakeAudioOutputDevice>(h.Router.LastMonitor);
        Assert.True(primary.DisposeCalled);
        Assert.True(monitor.DisposeCalled);
    }

    // ---- Trạng thái ----------------------------------------------------------

    [Fact]
    public async Task State_TroVeIdleSauKhiXong()
    {
        var h = Build();

        await h.Queue.TriggerAsync();

        Assert.Equal(SpeechState.Idle, h.Queue.State);
    }

    [Fact]
    public async Task StateChanged_BanSpeakingRoiIdle()
    {
        var h = Build();
        var states = new List<SpeechState>();
        h.Queue.StateChanged += (_, s) => states.Add(s);

        await h.Queue.TriggerAsync();

        Assert.Equal(new[] { SpeechState.Speaking, SpeechState.Idle }, states);
    }

    // ---- Text bị cắt --------------------------------------------------------

    [Fact]
    public async Task TriggerAsync_TextBiCat_ThongBaoChoNguoiDung()
    {
        var h = Build(clipboard: new NormalizedText("Da bi cat", WasTruncated: true));

        await h.Queue.TriggerAsync();

        Assert.Contains(h.Notifier.Messages,
            m => m.Level == NotifyLevel.Warning && m.Message.Contains("cắt"));
    }

    // ---- Kiểm tra phím tắt từ tray menu (chẩn đoán) --------------------------

    [Fact]
    public async Task TestRemoteHotkeyAsync_GuiDungHaiLanVaGiuDungThoiGian()
    {
        var h = Build();

        await h.Queue.TestRemoteHotkeyAsync(5000);

        Assert.Equal(new[] { "delay:400", "press", "delay:5000", "press" }, h.Log.Entries);
        Assert.All(h.Sender.Pressed,
            combo => Assert.Equal(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt), combo));
    }

    [Fact]
    public async Task TestRemoteHotkeyAsync_KhongTongHopKhongPhat()
    {
        var h = Build();

        await h.Queue.TestRemoteHotkeyAsync(5000);

        Assert.DoesNotContain("synthesize", h.Log.Entries);
        Assert.DoesNotContain("play", h.Log.Entries);
        Assert.Equal(0, h.Clipboard.ReadCount);
    }

    [Fact]
    public async Task TestRemoteHotkeyAsync_RemoteHotkeyTat_KhongGuiVaCanhBao()
    {
        var h = Build(remoteEnabled: false);

        await h.Queue.TestRemoteHotkeyAsync(5000);

        Assert.Empty(h.Sender.Pressed);
        Assert.Contains(h.Notifier.Messages, m => m.Level == NotifyLevel.Warning);
    }

    [Fact]
    public async Task TestRemoteHotkeyAsync_TroVeIdleSauKhiXong()
    {
        var h = Build();

        await h.Queue.TestRemoteHotkeyAsync(5000);

        Assert.Equal(SpeechState.Idle, h.Queue.State);
    }

    [Fact]
    public async Task TestRemoteHotkeyAsync_ChoThaPhimTruocKhiGuiLanDau()
    {
        var h = Build(modifiers: new FakeModifierKeyProbe(heldForCalls: 2));

        await h.Queue.TestRemoteHotkeyAsync(5000);

        Assert.Equal(new[] { 20, 20, 400, 5000 }, h.Clock.Delays);
    }

    [Fact]
    public async Task TestRemoteHotkeyAsync_ApDungCungKhoangLangVoiDuongDocThat()
    {
        // Menu test là bản so chiếu để chẩn đoán: nếu nó lắng khác đường đọc thật thì so sánh
        // hai đường không còn ý nghĩa gì.
        var h = Build();

        await h.Queue.TestRemoteHotkeyAsync(5000);

        Assert.Equal(400, h.Clock.Delays[0]);
    }

    // ---- EmergencyRelease (dùng bởi ProcessExit hook, BB-1) -----------------

    [Fact]
    public async Task EmergencyRelease_KhiDangDoc_PressThemMotLanDeTatTool()
    {
        var block = new TaskCompletionSource();
        var h = Build(blockPlay: block);

        var running = h.Queue.TriggerAsync();
        await WaitFor(() => h.Log.Entries.Contains("play"));

        h.Queue.EmergencyRelease();

        block.TrySetResult();
        await running;

        // Kiểm tra SAU khi phiên đọc đã kết thúc hẳn: nếu ReleaseHeldKey không nguyên tử,
        // phím thứ ba (do cả finally của TriggerAsync và EmergencyRelease cùng gửi) có thể
        // đến muộn hơn assertion cũ, khiến bug bị bỏ lọt. Đếm ở đây bắt được nó.
        Assert.Equal(2, h.Sender.Pressed.Count);
    }

    [Fact]
    public void EmergencyRelease_KhiDangIdle_KhongPress()
    {
        var h = Build();

        h.Queue.EmergencyRelease();

        Assert.Empty(h.Sender.Pressed);
    }

    private static async Task WaitFor(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
                throw new TimeoutException("Điều kiện không xảy ra trong thời gian cho phép.");
            await Task.Delay(10);
        }
    }
}
