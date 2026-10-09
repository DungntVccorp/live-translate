using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveTranslate.Config;

/// <summary>
/// Nạp <see cref="AppSettings"/> từ JSON. Tách <see cref="FromJson"/> khỏi <see cref="Load"/>
/// để toàn bộ phần ánh xạ và kiểm tra test được mà không phải chạm đĩa.
/// </summary>
public static class SettingsLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static AppSettings Load(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Không đọc được settings.json tại {path}.", ex);
        }

        return FromJson(text);
    }

    public static AppSettings FromJson(string json)
    {
        SettingsFile? file;
        try
        {
            file = JsonSerializer.Deserialize<SettingsFile>(json, Options);
        }
        catch (JsonException ex)
        {
            // KHÔNG nhắc lại nội dung file trong thông điệp: file chứa apiKey, còn thông điệp
            // thì đi ra MessageBox và ra log.
            throw new InvalidOperationException(
                $"settings.json không phải JSON hợp lệ (dòng {ex.LineNumber}).", ex);
        }

        var d = AppSettings.Default;
        var settings = new AppSettings(
            ApiKey: file?.ApiKey ?? d.ApiKey,
            Model: file?.Model ?? d.Model,
            TargetLanguageCode: file?.TargetLanguageCode ?? d.TargetLanguageCode,
            EchoTargetLanguage: file?.EchoTargetLanguage ?? d.EchoTargetLanguage,
            CaptureDeviceMatch: file?.Capture?.DeviceMatch ?? d.CaptureDeviceMatch,
            OutputDeviceMatch: file?.Output?.DeviceMatch ?? d.OutputDeviceMatch,
            GateThreshold: file?.Gate?.Threshold ?? d.GateThreshold,
            GateHangoverMs: file?.Gate?.HangoverMs ?? d.GateHangoverMs,
            RotateAfterSeconds: file?.Session?.RotateAfterSeconds ?? d.RotateAfterSeconds);

        var error = SettingsValidator.Validate(settings);
        if (error is not null) throw new InvalidOperationException(error);

        return settings;
    }

    /// <summary>
    /// Phản chiếu đúng hình dạng JSON lồng của spec §6. Mọi trường nullable để phân biệt
    /// "người dùng không ghi" với "người dùng ghi giá trị trùng mặc định".
    /// </summary>
    private sealed class SettingsFile
    {
        public string? ApiKey { get; set; }
        public string? Model { get; set; }
        public string? TargetLanguageCode { get; set; }
        public bool? EchoTargetLanguage { get; set; }
        public DeviceSection? Capture { get; set; }
        public DeviceSection? Output { get; set; }
        public GateSection? Gate { get; set; }
        public SessionSection? Session { get; set; }

        internal sealed class DeviceSection
        {
            public string? DeviceMatch { get; set; }
        }

        internal sealed class GateSection
        {
            public float? Threshold { get; set; }
            public int? HangoverMs { get; set; }
        }

        internal sealed class SessionSection
        {
            public int? RotateAfterSeconds { get; set; }
        }
    }
}
