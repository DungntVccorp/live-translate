using System.Text.Json.Nodes;
using LiveTranslate.Config;
using Xunit;

namespace LiveTranslate.Tests;

public class SettingsWriterNestedTests
{
    [Fact]
    public void Tao_muc_long_khi_chua_co()
    {
        const string json = """{ "apiKey": "BI-MAT-KHONG-DUOC-MAT", "capture": { "deviceMatch": "CABLE Input" } }""";

        var root = JsonNode.Parse(SettingsWriter.PatchDeviceMatch(json, "speak.capture", "Microphone (X)"))!;

        Assert.Equal("Microphone (X)", (string?)root["speak"]!["capture"]!["deviceMatch"]);
        Assert.Equal("BI-MAT-KHONG-DUOC-MAT", (string?)root["apiKey"]);
        Assert.Equal("CABLE Input", (string?)root["capture"]!["deviceMatch"]);
    }

    [Fact]
    public void Giu_khoa_la_trong_muc_speak()
    {
        const string json = """{ "speak": { "pushToTalk": { "key": "F9" }, "khoaLa": 1 } }""";

        var root = JsonNode.Parse(SettingsWriter.PatchDeviceMatch(json, "speak.output", "CABLE-B Input"))!;

        Assert.Equal("CABLE-B Input", (string?)root["speak"]!["output"]!["deviceMatch"]);
        Assert.Equal("F9", (string?)root["speak"]!["pushToTalk"]!["key"]);
        Assert.Equal(1, (int)root["speak"]!["khoaLa"]!);
    }

    [Fact]
    public void Khong_phan_biet_hoa_thuong_o_ca_hai_cap()
    {
        const string json = """{ "Speak": { "Capture": { "DeviceMatch": "cu" } } }""";

        var root = JsonNode.Parse(SettingsWriter.PatchDeviceMatch(json, "speak.capture", "moi"))!.AsObject();

        // Đúng MỘT khoá ở mỗi cấp: thêm "speak" cạnh "Speak" là tạo hai khoá cùng nghĩa.
        var speak = Assert.Single(root).Value!.AsObject();
        var capture = Assert.Single(speak).Value!.AsObject();
        var match = Assert.Single(capture);
        Assert.Equal("DeviceMatch", match.Key);
        Assert.Equal("moi", (string?)match.Value);
    }
}
