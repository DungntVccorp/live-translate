using LiveTranslate.Config;
using Xunit;

namespace LiveTranslate.Tests;

public class SettingsValidatorTests
{
    private static AppSettings Valid => AppSettings.Default with { ApiKey = "key-bat-ky" };

    [Fact]
    public void Cau_hinh_mac_dinh_kem_key_la_hop_le()
    {
        Assert.Null(SettingsValidator.Validate(Valid));
        Assert.Null(SettingsValidator.ValidateBeforeStart(Valid));
    }

    [Fact]
    public void Mac_dinh_khong_co_key_van_hop_le_o_muc_cau_hinh()
    {
        // settings.json được ship với apiKey rỗng, nên nạp file phải chạy được.
        // Thiếu key chỉ chặn lúc BẮT ĐẦU dịch.
        Assert.Null(SettingsValidator.Validate(AppSettings.Default));
    }

    [Fact]
    public void Thieu_key_thi_chan_luc_bat_dau()
    {
        var error = SettingsValidator.ValidateBeforeStart(AppSettings.Default);
        Assert.NotNull(error);
        Assert.Contains("apiKey", error);
    }

    [Fact]
    public void Model_rong_bi_tu_choi()
    {
        var error = SettingsValidator.Validate(Valid with { Model = "  " });
        Assert.NotNull(error);
        Assert.Contains("model", error);
    }

    [Fact]
    public void Hai_deviceMatch_giong_het_nhau_bi_tu_choi()
    {
        var error = SettingsValidator.Validate(
            Valid with { CaptureDeviceMatch = "CABLE Input", OutputDeviceMatch = "CABLE Input" });
        Assert.NotNull(error);
        Assert.Contains("vòng lặp", error);
    }

    [Fact]
    public void Mot_deviceMatch_la_chuoi_con_cua_cai_kia_cung_bi_tu_choi()
    {
        // "CABLE" khớp cả "CABLE Input". Hai chuỗi khác nhau, cùng một thiết bị.
        // So sánh bằng nhau thôi là để lọt đúng cái bẫy này.
        Assert.NotNull(SettingsValidator.Validate(
            Valid with { CaptureDeviceMatch = "CABLE", OutputDeviceMatch = "CABLE Input" }));
        Assert.NotNull(SettingsValidator.Validate(
            Valid with { CaptureDeviceMatch = "CABLE Input", OutputDeviceMatch = "CABLE" }));
    }

    [Fact]
    public void So_sanh_deviceMatch_khong_phan_biet_hoa_thuong()
    {
        Assert.NotNull(SettingsValidator.Validate(
            Valid with { CaptureDeviceMatch = "cable input", OutputDeviceMatch = "CABLE Input" }));
    }

    [Fact]
    public void deviceMatch_de_trong_bi_tu_choi()
    {
        Assert.NotNull(SettingsValidator.Validate(Valid with { CaptureDeviceMatch = "  " }));
        Assert.NotNull(SettingsValidator.Validate(Valid with { OutputDeviceMatch = "" }));
    }

    [Fact]
    public void targetLanguageCode_de_trong_bi_tu_choi()
    {
        Assert.NotNull(SettingsValidator.Validate(Valid with { TargetLanguageCode = "" }));
    }

    [Fact]
    public void Nguong_ngoai_khoang_0_1_bi_tu_choi()
    {
        Assert.NotNull(SettingsValidator.Validate(Valid with { GateThreshold = -0.1f }));
        Assert.NotNull(SettingsValidator.Validate(Valid with { GateThreshold = 1.5f }));
        Assert.Null(SettingsValidator.Validate(Valid with { GateThreshold = 0f }));
        Assert.Null(SettingsValidator.Validate(Valid with { GateThreshold = 1f }));
    }

    [Fact]
    public void Hangover_am_bi_tu_choi()
    {
        Assert.NotNull(SettingsValidator.Validate(Valid with { GateHangoverMs = -1 }));
    }

    [Fact]
    public void Xoay_phien_muon_hon_moc_goAway_bi_tu_choi()
    {
        // Đo được: goAway ở giây 540,6 của mỗi phiên. Xoay ở 540 trở lên là để server abort.
        var error = SettingsValidator.Validate(Valid with { RotateAfterSeconds = 540 });
        Assert.NotNull(error);
        Assert.Contains("540", error);
    }

    [Fact]
    public void Xoay_phien_539_van_duoc_chap_nhan()
    {
        Assert.Null(SettingsValidator.Validate(Valid with { RotateAfterSeconds = 539 }));
    }

    [Fact]
    public void Xoay_phien_khong_duong_bi_tu_choi()
    {
        Assert.NotNull(SettingsValidator.Validate(Valid with { RotateAfterSeconds = 0 }));
        Assert.NotNull(SettingsValidator.Validate(Valid with { RotateAfterSeconds = -5 }));
    }

    [Fact]
    public void Thong_diep_loi_khong_bao_gio_lo_apiKey()
    {
        var settings = AppSettings.Default with { ApiKey = "SIEU-BI-MAT", RotateAfterSeconds = 9999 };
        var error = SettingsValidator.Validate(settings);
        Assert.NotNull(error);
        Assert.DoesNotContain("SIEU-BI-MAT", error);
    }
}
