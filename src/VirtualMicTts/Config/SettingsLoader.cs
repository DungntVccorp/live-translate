using System.Text.Json;
using System.Text.Json.Serialization;
using VirtualMicTts.Input;

namespace VirtualMicTts.Config;

/// <summary>
/// Kết quả nạp cấu hình. <see cref="Settings"/> luôn có giá trị dùng được.
/// <see cref="FatalError"/> khác null nghĩa là app phải từ chối khởi động (BB-4).
/// </summary>
public sealed record SettingsLoadResult(
    AppSettings Settings,
    IReadOnlyList<string> Warnings,
    string? FatalError);

public static class SettingsLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static SettingsLoadResult Load(string? json)
    {
        var warnings = new List<string>();
        var defaults = AppSettings.Defaults;

        Dto? dto = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            warnings.Add("settings.json rỗng — dùng cấu hình mặc định.");
        }
        else
        {
            try
            {
                dto = JsonSerializer.Deserialize<Dto>(json, Options);
            }
            catch (JsonException ex)
            {
                warnings.Add($"settings.json sai cú pháp: {ex.Message} — dùng cấu hình mặc định.");
            }
        }

        if (dto is null)
            return new SettingsLoadResult(defaults, warnings, null);

        var trigger = ParseCombo(dto.TriggerHotkey, defaults.TriggerHotkey, "triggerHotkey", warnings);
        var remoteKeys = ParseCombo(dto.RemoteHotkey?.Keys, defaults.RemoteHotkey.Keys,
                                    "remoteHotkey.keys", warnings);

        if (dto.RemoteHotkey?.Mode is { } mode &&
            !string.Equals(mode, "toggle", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add($"remoteHotkey.mode='{mode}' không được hỗ trợ — dùng 'toggle'.");
        }

        var settings = new AppSettings(
            trigger,
            new OutputSettings(
                dto.Output?.DeviceMatch ?? defaults.Output.DeviceMatch,
                new MonitorSettings(
                    dto.Output?.Monitor?.Enabled ?? defaults.Output.Monitor.Enabled,
                    dto.Output?.Monitor?.DeviceMatch ?? defaults.Output.Monitor.DeviceMatch,
                    ClampFloat(dto.Output?.Monitor?.Volume, defaults.Output.Monitor.Volume,
                               0f, 1f, "output.monitor.volume", warnings))),
            new TtsSettings(
                dto.Tts?.Voice ?? defaults.Tts.Voice,
                ClampInt(dto.Tts?.Rate, defaults.Tts.Rate, -10, 10, "tts.rate", warnings),
                ClampInt(dto.Tts?.Volume, defaults.Tts.Volume, 0, 100, "tts.volume", warnings),
                dto.Tts?.AutoVoice ?? defaults.Tts.AutoVoice,
                NonBlank(dto.Tts?.VoiceByLanguage?.Vi, defaults.Tts.VoiceVi),
                NonBlank(dto.Tts?.VoiceByLanguage?.En, defaults.Tts.VoiceEn),
                ClampDouble(dto.Tts?.VietnameseThreshold, defaults.Tts.VietnameseThreshold,
                            0.0, 1.0, "tts.vietnameseThreshold", warnings)),
            new RemoteHotkeySettings(
                dto.RemoteHotkey?.Enabled ?? defaults.RemoteHotkey.Enabled,
                remoteKeys,
                ClampInt(dto.RemoteHotkey?.PreDelayMs, defaults.RemoteHotkey.PreDelayMs,
                         0, 5000, "remoteHotkey.preDelayMs", warnings),
                ClampInt(dto.RemoteHotkey?.PostDelayMs, defaults.RemoteHotkey.PostDelayMs,
                         0, 5000, "remoteHotkey.postDelayMs", warnings),
                ClampInt(dto.RemoteHotkey?.PostReleaseDelayMs, defaults.RemoteHotkey.PostReleaseDelayMs,
                         0, 5000, "remoteHotkey.postReleaseDelayMs", warnings)),
            new TextSettings(
                ClampInt(dto.Text?.MaxChars, defaults.Text.MaxChars,
                         1, 100_000, "text.maxChars", warnings)));

        // BB-4: hotkey vào trùng hotkey ra sẽ khiến SendInput tự kích hoạt lại chính app này.
        if (settings.TriggerHotkey == settings.RemoteHotkey.Keys)
        {
            var fatal = $"triggerHotkey và remoteHotkey.keys đều là '{settings.TriggerHotkey}'. " +
                        "Hai phím này phải khác nhau, nếu không app sẽ tự kích hoạt lại chính mình " +
                        "thành vòng lặp. Hãy sửa settings.json rồi mở lại app.";
            return new SettingsLoadResult(settings, warnings, fatal);
        }

        return new SettingsLoadResult(settings, warnings, null);
    }

    private static KeyCombo ParseCombo(string? text, KeyCombo fallback, string name, List<string> warnings)
    {
        if (text is null) return fallback;
        if (KeyCombo.TryParse(text, out var combo, out var error)) return combo!;
        warnings.Add($"{name}='{text}' không hợp lệ ({error}) — dùng '{fallback}'.");
        return fallback;
    }

    private static int ClampInt(int? value, int fallback, int min, int max, string name, List<string> warnings)
    {
        if (value is null) return fallback;
        if (value.Value >= min && value.Value <= max) return value.Value;
        var clamped = Math.Clamp(value.Value, min, max);
        warnings.Add($"{name}={value.Value} ngoài khoảng {min}..{max} — kẹp về {clamped}.");
        return clamped;
    }

    private static float ClampFloat(float? value, float fallback, float min, float max, string name, List<string> warnings)
    {
        if (value is null) return fallback;
        if (value.Value >= min && value.Value <= max) return value.Value;
        var clamped = Math.Clamp(value.Value, min, max);
        warnings.Add($"{name}={value.Value} ngoài khoảng {min}..{max} — kẹp về {clamped}.");
        return clamped;
    }

    private static double ClampDouble(double? value, double fallback, double min, double max,
                                      string name, List<string> warnings)
    {
        if (value is null) return fallback;
        if (value.Value >= min && value.Value <= max) return value.Value;
        var clamped = Math.Clamp(value.Value, min, max);
        warnings.Add($"{name}={value.Value} ngoài khoảng {min}..{max} — kẹp về {clamped}.");
        return clamped;
    }

    /// <summary>
    /// Trả về giá trị người dùng ghi, hoặc mặc định nếu họ để trống. Chuỗi rỗng/trắng coi như
    /// không ghi: nếu nhận nguyên, engine sẽ không tra được giọng nào và lùi âm thầm.
    /// </summary>
    private static string NonBlank(string? given, string fallback) =>
        string.IsNullOrWhiteSpace(given) ? fallback : given;

    private sealed class Dto
    {
        [JsonPropertyName("triggerHotkey")] public string? TriggerHotkey { get; set; }
        [JsonPropertyName("output")] public OutputDto? Output { get; set; }
        [JsonPropertyName("tts")] public TtsDto? Tts { get; set; }
        [JsonPropertyName("remoteHotkey")] public RemoteDto? RemoteHotkey { get; set; }
        [JsonPropertyName("text")] public TextDto? Text { get; set; }
    }

    private sealed class OutputDto
    {
        [JsonPropertyName("deviceMatch")] public string? DeviceMatch { get; set; }
        [JsonPropertyName("monitor")] public MonitorDto? Monitor { get; set; }
    }

    private sealed class MonitorDto
    {
        [JsonPropertyName("enabled")] public bool? Enabled { get; set; }
        [JsonPropertyName("deviceMatch")] public string? DeviceMatch { get; set; }
        [JsonPropertyName("volume")] public float? Volume { get; set; }
    }

    private sealed class TtsDto
    {
        [JsonPropertyName("voice")] public string? Voice { get; set; }
        [JsonPropertyName("rate")] public int? Rate { get; set; }
        [JsonPropertyName("volume")] public int? Volume { get; set; }
        [JsonPropertyName("autoVoice")] public bool? AutoVoice { get; set; }
        [JsonPropertyName("voiceByLanguage")] public VoiceByLanguageDto? VoiceByLanguage { get; set; }
        [JsonPropertyName("vietnameseThreshold")] public double? VietnameseThreshold { get; set; }
    }

    private sealed class VoiceByLanguageDto
    {
        [JsonPropertyName("vi")] public string? Vi { get; set; }
        [JsonPropertyName("en")] public string? En { get; set; }
    }

    private sealed class RemoteDto
    {
        [JsonPropertyName("enabled")] public bool? Enabled { get; set; }
        [JsonPropertyName("keys")] public string? Keys { get; set; }
        [JsonPropertyName("mode")] public string? Mode { get; set; }
        [JsonPropertyName("preDelayMs")] public int? PreDelayMs { get; set; }
        [JsonPropertyName("postDelayMs")] public int? PostDelayMs { get; set; }
        [JsonPropertyName("postReleaseDelayMs")] public int? PostReleaseDelayMs { get; set; }
    }

    private sealed class TextDto
    {
        [JsonPropertyName("maxChars")] public int? MaxChars { get; set; }
    }
}
