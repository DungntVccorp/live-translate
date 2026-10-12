using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiveTranslate.Config;

/// <summary>
/// Sửa đúng một trường trong settings.json và giữ nguyên mọi thứ còn lại.
/// </summary>
/// <remarks>
/// Cố ý vá cây JSON chứ KHÔNG tuần tự hoá <see cref="AppSettings"/> ngược ra file. File này là
/// của người dùng: nó chứa <c>apiKey</c> và có thể chứa cả khoá mà bản này chưa biết tới. Ghi đè
/// bằng bản tuần tự hoá của một record tám trường là lặng lẽ xoá mất những thứ đó.
/// </remarks>
public static class SettingsWriter
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    /// <summary>
    /// Đặt <c>&lt;section&gt;.deviceMatch</c> thành <paramref name="deviceName"/>, trả về JSON mới.
    /// </summary>
    /// <param name="section">"capture", "output", "speak.capture" hoặc "speak.output" — đường dẫn chấm.</param>
    public static string PatchDeviceMatch(string json, string section, string deviceName)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(json, documentOptions: ParseOptions);
        }
        catch (JsonException ex)
        {
            // KHÔNG nhắc lại nội dung file: nó chứa apiKey, còn thông điệp thì đi ra MessageBox.
            throw new InvalidOperationException(
                $"settings.json không phải JSON hợp lệ (dòng {ex.LineNumber}).", ex);
        }

        if (parsed is not JsonObject root)
            throw new InvalidOperationException("settings.json phải là một đối tượng JSON.");

        var target = root;
        foreach (var part in section.Split('.')) target = ChildObject(target, part);

        target[FindKey(target, "deviceMatch")] = deviceName;

        return root.ToJsonString(WriteOptions);
    }

    /// <summary>
    /// Tìm khoá đang có theo kiểu KHÔNG phân biệt hoa thường, vì SettingsLoader đọc cũng không
    /// phân biệt. Thêm thẳng "capture" trong khi file đã có "Capture" sẽ tạo hai khoá cùng nghĩa,
    /// và lúc nạp lại thì may rủi cái nào thắng.
    /// </summary>
    private static string FindKey(JsonObject obj, string name) =>
        obj.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Key ?? name;

    /// <summary>Đối tượng con theo tên; chưa có (hoặc không phải đối tượng) thì tạo mới.</summary>
    private static JsonObject ChildObject(JsonObject parent, string name)
    {
        var key = FindKey(parent, name);
        if (parent[key] is not JsonObject child)
        {
            child = new JsonObject();
            parent[key] = child;
        }
        return child;
    }
}
