using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiveTranslate.Core;

/// <summary>Những gì một frame từ server mang tới. Trường nào không có thì null.</summary>
public sealed record ServerEvent
{
    public bool SetupComplete { get; init; }
    public string? InputTranscript { get; init; }
    public string? InputLanguage { get; init; }
    public string? OutputTranscript { get; init; }
    public byte[]? Audio { get; init; }
    public string? ResumptionHandle { get; init; }
    public string? GoAwayTimeLeft { get; init; }
}

/// <summary>
/// Dựng và đọc tin nhắn của Gemini Live API.
/// </summary>
/// <remarks>
/// TOÀN BỘ kiến thức giao thức nằm ở đây, có chủ ý: model đang là bản preview nên tên model và
/// hình dạng cấu hình đều có thể đổi, và tập trung một chỗ nghĩa là chỗ phải sửa chỉ có một.
///
/// Hai điểm TRÁI TÀI LIỆU chính thức, mua bằng lỗi server thật — đừng "sửa cho đúng doc":
/// 1. inputAudioTranscription / outputAudioTranscription nằm ở cấp setup, KHÔNG trong
///    generationConfig. Đặt sai chỗ: 1007 InvalidPayloadData.
/// 2. Base64 phải dùng encoder relaxed, nếu không '+' bị escape thành + và payload phồng
///    lên vô ích trên một đường gửi chạy suốt cuộc họp.
/// </remarks>
public static class LiveMessages
{
    /// <summary>
    /// Tên model mặc định. Người dùng đổi được qua khoá <c>model</c> trong settings.json.
    /// </summary>
    /// <remarks>
    /// Tên nằm ở đây vì nó là kiến thức giao thức, và đặc tả API nói chỉ có MỘT model hỗ trợ
    /// <c>translationConfig</c>: các live model khác là model hội thoại audio chung, không có
    /// trường đó và server trả 1007 InvalidPayloadData. Nên đây không phải một danh sách để
    /// chọn — nó là tên của bản preview, và sẽ phải đổi khi Google đổi nó. Đó lý do nó nằm
    /// trong settings.json: đổi tên không cần build lại exe.
    /// </remarks>
    public const string DefaultModel = "models/gemini-3.5-live-translate-preview";

    /// <summary>API bắt buộc: PCM 16-bit mono little-endian ở tần số này.</summary>
    public const int WireRate = 16000;

    /// <summary>API trả về ở tần số khác hẳn đầu vào. Phải resample hai chiều.</summary>
    public const int BackRate = 24000;

    /// <summary>100ms ở 16kHz mono 16-bit. Nhịp chunk mà tài liệu API khuyến nghị.</summary>
    public const int ChunkBytes = 3200;

    private static readonly JsonSerializerOptions Wire = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Setup(string model, string targetLanguageCode, bool echoTargetLanguage,
                               string? resumeHandle)
    {
        var setup = new JsonObject
        {
            ["model"] = model,
            ["generationConfig"] = new JsonObject
            {
                ["responseModalities"] = new JsonArray("AUDIO"),
                ["translationConfig"] = new JsonObject
                {
                    ["targetLanguageCode"] = targetLanguageCode,
                    ["echoTargetLanguage"] = echoTargetLanguage,
                },
            },
            // Ở CẤP SETUP. Xem remarks của lớp.
            ["inputAudioTranscription"] = new JsonObject(),
            ["outputAudioTranscription"] = new JsonObject(),
        };

        // Chỉ gắn khi thực sự có handle: hình dạng không có trường này đã được server chấp
        // nhận rồi, không đụng vào cái đang chạy khi chưa cần.
        if (!string.IsNullOrEmpty(resumeHandle))
            setup["sessionResumption"] = new JsonObject { ["handle"] = resumeHandle };

        return new JsonObject { ["setup"] = setup }.ToJsonString(Wire);
    }

    public static string AudioChunk(byte[] pcm16, int count) =>
        new JsonObject
        {
            ["realtimeInput"] = new JsonObject
            {
                ["audio"] = new JsonObject
                {
                    ["data"] = Convert.ToBase64String(pcm16, 0, count),
                    ["mimeType"] = "audio/pcm;rate=" + WireRate,
                },
            },
        }.ToJsonString(Wire);

    /// <summary>Ném <see cref="JsonException"/> nếu JSON hỏng. Người gọi quyết định bỏ qua hay không.</summary>
    public static ServerEvent Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var setupComplete = root.TryGetProperty("setupComplete", out _);

        // Chuỗi rỗng chứ không phải null khi có goAway mà không kèm timeLeft: bản thân sự
        // hiện diện của goAway mới là tín hiệu cần hành động.
        string? goAwayTimeLeft = null;
        if (root.TryGetProperty("goAway", out var goAway))
            goAwayTimeLeft = goAway.TryGetProperty("timeLeft", out var tl) ? tl.ToString() : "";

        string? handle = null;
        if (root.TryGetProperty("sessionResumptionUpdate", out var sru)
            && sru.TryGetProperty("newHandle", out var h)
            && h.GetString() is { Length: > 0 } value)
        {
            handle = value;
        }

        if (!root.TryGetProperty("serverContent", out var content))
        {
            return new ServerEvent
            {
                SetupComplete = setupComplete,
                ResumptionHandle = handle,
                GoAwayTimeLeft = goAwayTimeLeft,
            };
        }

        string? inputText = null, inputLang = null, outputText = null;

        if (content.TryGetProperty("inputTranscription", out var it))
        {
            inputText = it.TryGetProperty("text", out var t) ? t.GetString() : null;
            inputLang = it.TryGetProperty("languageCode", out var l) ? l.GetString() : null;
        }

        if (content.TryGetProperty("outputTranscription", out var ot)
            && ot.TryGetProperty("text", out var otText))
        {
            outputText = otText.GetString();
        }

        return new ServerEvent
        {
            SetupComplete = setupComplete,
            ResumptionHandle = handle,
            GoAwayTimeLeft = goAwayTimeLeft,
            InputTranscript = inputText,
            InputLanguage = inputLang,
            OutputTranscript = outputText,
            Audio = ReadAudio(content),
        };
    }

    private static byte[]? ReadAudio(JsonElement content)
    {
        if (!content.TryGetProperty("modelTurn", out var modelTurn)
            || !modelTurn.TryGetProperty("parts", out var parts)
            || parts.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        // Một frame có thể mang nhiều part. Nối theo đúng thứ tự, sai thứ tự là méo tiếng.
        using var buffer = new MemoryStream();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("inlineData", out var inline)
                && inline.TryGetProperty("data", out var data)
                && data.GetString() is { Length: > 0 } base64)
            {
                buffer.Write(Convert.FromBase64String(base64));
            }
        }

        return buffer.Length == 0 ? null : buffer.ToArray();
    }
}
