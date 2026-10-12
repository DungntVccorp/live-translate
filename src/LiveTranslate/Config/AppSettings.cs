using LiveTranslate.Core;

namespace LiveTranslate.Config;

/// <summary>
/// Cấu hình đã nạp và đã kiểm, dạng phẳng. Hình dạng JSON lồng nằm ở <c>SettingsFile</c>.
/// </summary>
public sealed record AppSettings(
    string ApiKey,
    string Model,
    string TargetLanguageCode,
    bool EchoTargetLanguage,
    string CaptureDeviceMatch,
    string OutputDeviceMatch,
    float GateThreshold,
    int GateHangoverMs,
    int RotateAfterSeconds,
    SpeakSettings? Speak = null)   // null = không có mục speak: nút "Bật dịch nói" bị mờ
{
    /// <summary>
    /// Giá trị mặc định, cũng là thứ được ship trong settings.json. Mọi hằng số ở đây đều là
    /// số đo được trên máy đích, không phải số đoán.
    /// </summary>
    public static AppSettings Default { get; } = new(
        ApiKey: "",
        Model: LiveMessages.DefaultModel,
        TargetLanguageCode: "vi",
        EchoTargetLanguage: true,
        CaptureDeviceMatch: "CABLE Input (VB-Audio Virtual Cable)",
        OutputDeviceMatch: "Headphones",
        GateThreshold: 0.005f,
        GateHangoverMs: 600,
        RotateAfterSeconds: 510);
}
