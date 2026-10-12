using LiveTranslate.Config;
using Xunit;

namespace LiveTranslate.Tests;

public class SettingsWriterTests
{
    private const string Day = """
        {
          "apiKey": "BI-MAT-KHONG-DUOC-MAT",
          "targetLanguageCode": "vi",
          "capture": { "deviceMatch": "CABLE Input" },
          "output":  { "deviceMatch": "Headphones" },
          "khoaLaHoac": { "banNayChuaBiet": 42 }
        }
        """;

    [Fact]
    public void Doi_duoc_mot_thiet_bi_ma_khong_lam_mat_gi_khac()
    {
        var sua = SettingsWriter.PatchDeviceMatch(Day, "output", "Loa ngoai (Realtek)");
        var settings = SettingsLoader.FromJson(sua);

        Assert.Equal("Loa ngoai (Realtek)", settings.OutputDeviceMatch);

        // Đây mới là điều quan trọng: vá chứ không phải ghi đè. Mất apiKey nghĩa là người dùng
        // phải đi lấy lại key chỉ vì bấm đổi tai nghe.
        Assert.Equal("BI-MAT-KHONG-DUOC-MAT", settings.ApiKey);
        Assert.Equal("CABLE Input", settings.CaptureDeviceMatch);

        // Khoá bản này chưa biết tới cũng phải còn nguyên.
        Assert.Contains("banNayChuaBiet", sua, StringComparison.Ordinal);
    }

    [Fact]
    public void Thieu_han_muc_thi_tao_moi()
    {
        var sua = SettingsWriter.PatchDeviceMatch("""{"apiKey":"k"}""", "capture", "CABLE Input");

        Assert.Equal("CABLE Input", SettingsLoader.FromJson(sua).CaptureDeviceMatch);
        Assert.Equal("k", SettingsLoader.FromJson(sua).ApiKey);
    }

    [Fact]
    public void Viet_hoa_khac_kieu_thi_sua_dung_khoa_do_chu_khong_them_khoa_thu_hai()
    {
        // SettingsLoader đọc không phân biệt hoa thường, nên file có thể viết "Output". Thêm
        // thẳng một khoá "output" nữa sẽ tạo hai khoá cùng nghĩa và lúc nạp thì may rủi cái nào
        // thắng — chính là kiểu lỗi không ai chẩn đoán được.
        var sua = SettingsWriter.PatchDeviceMatch(
            """{"apiKey":"k","Output":{"DeviceMatch":"Headphones"}}""", "output", "Loa ngoai");

        Assert.Equal("Loa ngoai", SettingsLoader.FromJson(sua).OutputDeviceMatch);
        Assert.DoesNotContain("\"output\"", sua, StringComparison.Ordinal);
    }

    [Fact]
    public void JSON_hong_thi_nem_ma_khong_nhac_lai_noi_dung_file()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => SettingsWriter.PatchDeviceMatch("""{"apiKey":"BI-MAT",,,""", "output", "Loa"));

        // Thông điệp này đi ra MessageBox và ra log. Nó không được mang theo apiKey.
        Assert.DoesNotContain("BI-MAT", ex.Message, StringComparison.Ordinal);
    }
}
