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

    /// <summary>
    /// deviceMatch khớp theo chuỗi con, nên "CABLE" và "CABLE Input" là hai chuỗi khác nhau
    /// mà trỏ cùng một thiết bị. So sánh bằng nhau thôi là để lọt đúng cái bẫy đó.
    /// </summary>
    private static bool MayResolveToSameDevice(string a, string b) =>
        a.Contains(b, StringComparison.OrdinalIgnoreCase)
        || b.Contains(a, StringComparison.OrdinalIgnoreCase);
}
