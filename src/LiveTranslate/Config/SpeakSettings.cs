namespace LiveTranslate.Config;

/// <summary>
/// Cấu hình riêng của chiều nói (mục <c>speak</c> trong settings.json). <c>apiKey</c>, <c>model</c>
/// và <c>session.rotateAfterSeconds</c> KHÔNG nằm đây: hai chiều dùng chung.
/// </summary>
public sealed record SpeakSettings(
    string TargetLanguageCode,
    bool EchoTargetLanguage,
    string CaptureDeviceMatch,
    string OutputDeviceMatch,
    Keys PushToTalkKey,
    int PushToTalkTailMs,
    float GateThreshold,
    int GateHangoverMs)
{
    /// <summary>
    /// Mặc định khi một trường con của <c>speak</c> vắng. <see cref="CaptureDeviceMatch"/> cố ý
    /// rỗng — tên mic khác nhau trên mỗi máy, đoán sai là dịch nhầm thiết bị — và bộ kiểm từ chối
    /// nó. Gate bằng 0: phím là tín hiệu chính, giữ phím là gửi mọi chunk không phải im lặng tuyệt
    /// đối (mic thật luôn có nhiễu nền nên thực tế là gửi hết).
    /// </summary>
    public static SpeakSettings Default { get; } = new(
        TargetLanguageCode: "ja",
        EchoTargetLanguage: true,
        CaptureDeviceMatch: "",
        OutputDeviceMatch: "Hi-Fi Cable Input (VB-Audio Hi-Fi Cable)",
        PushToTalkKey: Keys.F8,
        PushToTalkTailMs: 300,
        GateThreshold: 0f,
        GateHangoverMs: 0);

    /// <summary>
    /// Bản <see cref="AppSettings"/> cho engine của chiều nói: trường chiều nói đè lên, trường
    /// dùng chung giữ nguyên. <c>Speak</c> của kết quả là null — engine không cần biết có hai chiều.
    /// </summary>
    public AppSettings ApplyTo(AppSettings shared) => shared with
    {
        TargetLanguageCode = TargetLanguageCode,
        EchoTargetLanguage = EchoTargetLanguage,
        CaptureDeviceMatch = CaptureDeviceMatch,
        OutputDeviceMatch = OutputDeviceMatch,
        GateThreshold = GateThreshold,
        GateHangoverMs = GateHangoverMs,
        Speak = null,
    };
}
