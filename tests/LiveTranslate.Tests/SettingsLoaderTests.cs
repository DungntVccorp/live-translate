using LiveTranslate.Config;
using Xunit;

namespace LiveTranslate.Tests;

public class SettingsLoaderTests
{
    private const string Full = """
        {
          "apiKey": "key-cua-toi",
          "model": "models/le-model-moi",
          "targetLanguageCode": "ja",
          "echoTargetLanguage": false,
          "capture": { "deviceMatch": "CABLE In 16ch" },
          "output":  { "deviceMatch": "Speakers" },
          "gate":    { "threshold": 0.02, "hangoverMs": 900 },
          "session": { "rotateAfterSeconds": 400 }
        }
        """;

    [Fact]
    public void Doc_du_moi_truong()
    {
        var s = SettingsLoader.FromJson(Full);

        Assert.Equal("key-cua-toi", s.ApiKey);
        Assert.Equal("models/le-model-moi", s.Model);
        Assert.Equal("ja", s.TargetLanguageCode);
        Assert.False(s.EchoTargetLanguage);
        Assert.Equal("CABLE In 16ch", s.CaptureDeviceMatch);
        Assert.Equal("Speakers", s.OutputDeviceMatch);
        Assert.Equal(0.02f, s.GateThreshold, 4);
        Assert.Equal(900, s.GateHangoverMs);
        Assert.Equal(400, s.RotateAfterSeconds);
    }

    [Fact]
    public void File_rong_thi_dung_toan_bo_mac_dinh()
    {
        Assert.Equal(AppSettings.Default, SettingsLoader.FromJson("{}"));
    }

    [Fact]
    public void Thieu_mot_nhom_thi_ca_nhom_do_dung_mac_dinh()
    {
        var s = SettingsLoader.FromJson("""{"apiKey":"k"}""");

        Assert.Equal("k", s.ApiKey);
        Assert.Equal(AppSettings.Default.CaptureDeviceMatch, s.CaptureDeviceMatch);
        Assert.Equal(AppSettings.Default.GateThreshold, s.GateThreshold);
        Assert.Equal(AppSettings.Default.RotateAfterSeconds, s.RotateAfterSeconds);
    }

    [Fact]
    public void Thieu_mot_khoa_trong_nhom_thi_chi_khoa_do_dung_mac_dinh()
    {
        var s = SettingsLoader.FromJson("""{"gate":{"hangoverMs":250}}""");

        Assert.Equal(250, s.GateHangoverMs);
        Assert.Equal(AppSettings.Default.GateThreshold, s.GateThreshold);
    }

    [Fact]
    public void So_thap_phan_doc_theo_chuan_JSON_khong_theo_locale()
    {
        // Máy đích chạy locale vi-VN dùng dấu phẩy thập phân. JSON luôn dùng dấu chấm.
        // Nếu chỗ này đọc theo locale thì 0.02 thành 2 và cổng năng lượng chặn sạch mọi thứ.
        Assert.Equal(0.02f, SettingsLoader.FromJson("""{"gate":{"threshold":0.02}}""").GateThreshold, 4);
    }

    [Fact]
    public void Cau_hinh_khong_hop_le_thi_nem_kem_ly_do()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => SettingsLoader.FromJson("""{"session":{"rotateAfterSeconds":600}}"""));
        Assert.Contains("540", ex.Message);
    }

    [Fact]
    public void JSON_hong_thi_nem_kem_ly_do_doc_duoc()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SettingsLoader.FromJson("{hong"));
        Assert.Contains("settings.json", ex.Message);
    }

    [Fact]
    public void Loi_JSON_hong_khong_lo_noi_dung_file()
    {
        // File chứa key thật. Thông điệp lỗi đi ra MessageBox nên không được nhắc lại nội dung.
        var ex = Assert.Throws<InvalidOperationException>(
            () => SettingsLoader.FromJson("""{"apiKey":"SIEU-BI-MAT", hong}"""));
        Assert.DoesNotContain("SIEU-BI-MAT", ex.Message);
    }
}
