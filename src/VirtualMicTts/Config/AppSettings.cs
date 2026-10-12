using VirtualMicTts.Input;

namespace VirtualMicTts.Config;

public sealed record MonitorSettings(bool Enabled, string DeviceMatch, float Volume);

public sealed record OutputSettings(string DeviceMatch, MonitorSettings Monitor);

/// <param name="Voice">Giọng dùng khi <paramref name="AutoVoice"/> tắt, và là đường lùi chung.</param>
/// <param name="AutoVoice">Bật thì chọn giọng theo ngôn ngữ chủ đạo của từng đoạn text.</param>
/// <param name="VoiceVi">Giọng đọc tiếng Việt. JSON: <c>tts.voiceByLanguage.vi</c>.</param>
/// <param name="VoiceEn">Giọng đọc tiếng Anh. JSON: <c>tts.voiceByLanguage.en</c>.</param>
/// <param name="VietnameseThreshold">Tỷ lệ chữ cái có dấu tiếng Việt để coi là tiếng Việt.</param>
/// <remarks>
/// Hai trường string chứ không phải một từ điển, dù JSON vẫn là object có khoá. Vì
/// <see cref="AppSettings"/> là record và record so sánh <c>IReadOnlyDictionary</c> bằng THAM
/// CHIẾU — mỗi lần <c>Load</c> dựng từ điển mới thì mọi test so sánh nguyên khối
/// <c>Assert.Equal(AppSettings.Defaults, ...)</c> sẽ đỏ. Và từ điển ở đây là tính tổng quát giả:
/// <c>LanguageDetector</c> chỉ trả về được "vi" hoặc "en", nên không có khoá thứ ba nào tra tới.
/// </remarks>
public sealed record TtsSettings(
    string Voice,
    int Rate,
    int Volume,
    bool AutoVoice,
    string VoiceVi,
    string VoiceEn,
    double VietnameseThreshold);

/// <summary>Chỉ hỗ trợ chế độ toggle: gửi phím một lần trước khi phát, một lần sau khi phát.</summary>
/// <param name="PostReleaseDelayMs">
/// Khoảng lắng sau khi người dùng đã thả phím tắt kích hoạt, trước khi gửi phím ra ngoài.
/// Cần thiết vì công cụ đích thường có debounce (bỏ qua trigger đến quá gần sự kiện bàn phím
/// trước đó, để tránh fire hai lần) — phím synthetic đi ra chỉ vài ms sau cú key-up vật lý sẽ
/// rơi đúng vào cửa sổ đó. Là núm tinh chỉnh: mỗi công cụ có ngưỡng debounce khác nhau nên
/// không có con số nào đúng cho mọi máy.
/// </param>
public sealed record RemoteHotkeySettings(
    bool Enabled, KeyCombo Keys, int PreDelayMs, int PostDelayMs, int PostReleaseDelayMs);

public sealed record TextSettings(int MaxChars);

public sealed record AppSettings(
    KeyCombo TriggerHotkey,
    OutputSettings Output,
    TtsSettings Tts,
    RemoteHotkeySettings RemoteHotkey,
    TextSettings Text)
{
    public static AppSettings Defaults { get; } = new(
        new KeyCombo(KeyModifiers.Ctrl | KeyModifiers.Alt, VirtualKey.S),
        new OutputSettings("CABLE Input", new MonitorSettings(false, "", 0.6f)),
        new TtsSettings("Microsoft Zira Desktop", 0, 100,
                        AutoVoice: true,
                        VoiceVi: "Microsoft An",
                        VoiceEn: "Microsoft Zira Desktop",
                        VietnameseThreshold: 0.05),
        new RemoteHotkeySettings(true, new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt),
                                 150, 250, 400),
        new TextSettings(2000));
}
