namespace LiveTranslate.Config;

/// <summary>
/// Trả về thông điệp lỗi tiếng Việt, hoặc <c>null</c> nếu hợp lệ.
/// </summary>
/// <remarks>
/// Thông điệp lỗi KHÔNG BAO GIỜ được chứa <c>ApiKey</c>: chúng đi ra MessageBox và ra log.
/// </remarks>
public static class SettingsValidator
{
    /// <summary>
    /// Đo được trên hai phiên liên tiếp: server gửi goAway ở giây 540,6 của mỗi phiên.
    /// Xoay muộn hơn mốc này là để server abort thay vì ta chủ động đóng.
    /// </summary>
    public const int MaxRotateAfterSeconds = 540;

    /// <summary>Ghi trong mọi thông điệp về phím: đây là cái bẫy người dùng không tự đoán ra.</summary>
    internal const string KeyNotSwallowed =
        "Phím KHÔNG bị nuốt: nó vẫn tới app đang focus, nên chọn phím app họp không dùng.";

    public static string? Validate(AppSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.Model))
            return "model không được để trống.";

        if (string.IsNullOrWhiteSpace(s.TargetLanguageCode))
            return "targetLanguageCode không được để trống.";

        if (string.IsNullOrWhiteSpace(s.CaptureDeviceMatch))
            return "capture.deviceMatch không được để trống.";

        if (string.IsNullOrWhiteSpace(s.OutputDeviceMatch))
            return "output.deviceMatch không được để trống.";

        if (MayResolveToSameDevice(s.CaptureDeviceMatch, s.OutputDeviceMatch))
            return "capture.deviceMatch và output.deviceMatch có thể trỏ cùng một thiết bị. "
                 + "Bản dịch sẽ bị bắt lại rồi dịch tiếp, thành vòng lặp vô hạn.";

        if (s.GateThreshold is < 0f or > 1f)
            return "gate.threshold phải nằm trong khoảng 0..1.";

        if (s.GateHangoverMs < 0)
            return "gate.hangoverMs không được âm.";

        if (s.RotateAfterSeconds <= 0)
            return "session.rotateAfterSeconds phải lớn hơn 0.";

        if (s.RotateAfterSeconds >= MaxRotateAfterSeconds)
            return $"session.rotateAfterSeconds phải nhỏ hơn {MaxRotateAfterSeconds}. "
                 + "Server gửi goAway ở giây 540,6 của mỗi phiên; xoay muộn hơn thế là để "
                 + "server abort thay vì mình chủ động đóng.";

        if (s.Speak is not null) return ValidateSpeak(s.Speak, s.CaptureDeviceMatch);

        return null;
    }

    /// <summary>Kiểm thêm những gì chỉ cần khi thực sự bắt đầu dịch.</summary>
    public static string? ValidateBeforeStart(AppSettings s)
    {
        var error = Validate(s);
        if (error is not null) return error;

        if (string.IsNullOrWhiteSpace(s.ApiKey))
            return "Chưa có apiKey trong settings.json. "
                 + "Lấy key tại https://aistudio.google.com/apikey rồi tải lại cấu hình.";

        return null;
    }

    private static string? ValidateSpeak(SpeakSettings sp, string listenCapture)
    {
        if (string.IsNullOrWhiteSpace(sp.TargetLanguageCode))
            return "speak.targetLanguageCode không được để trống.";

        if (string.IsNullOrWhiteSpace(sp.CaptureDeviceMatch))
            return "speak.capture.deviceMatch bắt buộc khi có mục speak — tên mic khác nhau trên mỗi "
                 + "máy, đoán sai là dịch nhầm thiết bị. Chọn mic trong menu \"Mic\" hoặc ghi vào settings.json.";

        if (string.IsNullOrWhiteSpace(sp.OutputDeviceMatch))
            return "speak.output.deviceMatch không được để trống.";

        if (sp.GateThreshold is < 0f or > 1f)
            return "speak.gate.threshold phải nằm trong khoảng 0..1.";

        if (sp.GateHangoverMs < 0)
            return "speak.gate.hangoverMs không được âm.";

        if (sp.PushToTalkTailMs < 0)
            return "speak.pushToTalk.tailMs không được âm.";

        // Một phím đơn là một mã VK trong 1..254 có tên. Ngoài khoảng đó là None hoặc có cờ
        // modifier (Control, "F8, Shift", KeyCode); trong khoảng mà không có tên là số rác.
        if (sp.PushToTalkKey is <= Keys.None or > Keys.OemClear || !Enum.IsDefined(sp.PushToTalkKey))
            return "speak.pushToTalk.key chỉ nhận MỘT phím đơn có tên trong System.Windows.Forms.Keys, "
                 + "ví dụ \"F8\" — không nhận tổ hợp Ctrl/Shift/Alt, không nhận \"None\". " + KeyNotSwallowed;

        // Chống vòng lặp chéo: tiếng Nhật bơm vào speak.output mà chiều nghe lại bắt chính thiết
        // bị đó thì nó bị dịch ngược về tai người dùng.
        if (MayResolveToSameDevice(sp.OutputDeviceMatch, listenCapture))
            return "speak.output.deviceMatch và capture.deviceMatch (chiều nghe) có thể trỏ cùng một "
                 + "thiết bị. Tiếng Nhật bơm vào app họp sẽ bị chiều nghe bắt lại rồi dịch về tai bạn.";

        return null;
    }

    /// <summary>
    /// deviceMatch khớp theo chuỗi con, nên "CABLE" và "CABLE Input" là hai chuỗi khác nhau
    /// mà trỏ cùng một thiết bị. So sánh bằng nhau thôi là để lọt đúng cái bẫy đó.
    /// </summary>
    private static bool MayResolveToSameDevice(string a, string b) =>
        a.Contains(b, StringComparison.OrdinalIgnoreCase)
        || b.Contains(a, StringComparison.OrdinalIgnoreCase);
}
