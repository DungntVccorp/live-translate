using LiveTranslate.Config;
using Xunit;

namespace LiveTranslate.Tests;

public class SpeakSettingsTests
{
    private const string Mic = """{ "speak": { "capture": { "deviceMatch": "Microphone (AB13X" } } }""";

    private static string WithKey(string key) =>
        $$"""{ "speak": { "capture": { "deviceMatch": "Microphone" }, "pushToTalk": { "key": "{{key}}" } } }""";

    // ---- SettingsLoader ----

    [Fact]
    public void Khong_co_speak_thi_Speak_null()
    {
        var s = SettingsLoader.FromJson("""{ "apiKey": "k" }""");
        Assert.Null(s.Speak);
    }

    [Fact]
    public void Doc_du_moi_truong_cua_speak()
    {
        var s = SettingsLoader.FromJson("""
            {
              "speak": {
                "targetLanguageCode": "en",
                "echoTargetLanguage": false,
                "capture": { "deviceMatch": "Microphone (AB13X" },
                "output":  { "deviceMatch": "CABLE-B Input" },
                "pushToTalk": { "key": "F9", "tailMs": 450 },
                "gate": { "threshold": 0.01, "hangoverMs": 200 }
              }
            }
            """);

        Assert.Equal(
            new SpeakSettings("en", false, "Microphone (AB13X", "CABLE-B Input", Keys.F9, 450, 0.01f, 200),
            s.Speak);
    }

    [Fact]
    public void Vang_truong_thi_lay_mac_dinh_tru_mic()
    {
        var s = SettingsLoader.FromJson(Mic);
        Assert.Equal(SpeakSettings.Default with { CaptureDeviceMatch = "Microphone (AB13X" }, s.Speak);
        Assert.Equal(Keys.F8, s.Speak!.PushToTalkKey);
        Assert.Equal("Hi-Fi Cable Input (VB-Audio Hi-Fi Cable)", s.Speak.OutputDeviceMatch);
    }

    [Fact]
    public void Speak_rong_thi_loi_vi_mic_khong_co_mac_dinh()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SettingsLoader.FromJson("""{ "speak": {} }"""));
        Assert.Contains("speak.capture.deviceMatch", ex.Message);
    }

    [Theory]
    [InlineData("F99")]
    [InlineData("Control")]
    [InlineData("F8, Shift")]
    [InlineData("None")]
    public void Phim_sai_hoac_to_hop_thi_loi(string key)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SettingsLoader.FromJson(WithKey(key)));
        Assert.Contains("speak.pushToTalk.key", ex.Message);
        Assert.Contains("KHÔNG bị nuốt", ex.Message);
    }

    [Fact]
    public void Ten_phim_khong_phan_biet_hoa_thuong()
    {
        Assert.Equal(Keys.F9, SettingsLoader.FromJson(WithKey("f9")).Speak!.PushToTalkKey);
    }

    [Fact]
    public void TailMs_am_thi_loi()
    {
        var json = """{ "speak": { "capture": { "deviceMatch": "Microphone" }, "pushToTalk": { "tailMs": -1 } } }""";
        var ex = Assert.Throws<InvalidOperationException>(() => SettingsLoader.FromJson(json));
        Assert.Contains("speak.pushToTalk.tailMs", ex.Message);
    }

    // ---- SettingsValidator ----

    private static AppSettings WithSpeak(SpeakSettings sp) => AppSettings.Default with { Speak = sp };

    [Fact]
    public void Speak_mac_dinh_co_mic_la_hop_le()
    {
        var s = WithSpeak(SpeakSettings.Default with { CaptureDeviceMatch = "Microphone (AB13X" });
        Assert.Null(SettingsValidator.Validate(s));
    }

    [Fact]
    public void Speak_output_trung_capture_chieu_nghe_la_vong_lap_cheo()
    {
        // Chiều nghe bắt "CABLE Input"; "CABLE" là chuỗi con của nó nên có thể trỏ cùng thiết bị.
        var s = WithSpeak(SpeakSettings.Default with { CaptureDeviceMatch = "Microphone", OutputDeviceMatch = "CABLE" });
        var error = SettingsValidator.Validate(s);
        Assert.NotNull(error);
        Assert.Contains("speak.output.deviceMatch", error);
    }

    [Theory]
    [InlineData((Keys)7)]
    [InlineData(Keys.KeyCode)]
    public void Phim_khong_phai_mot_phim_don_thi_loi(Keys key)
    {
        var s = WithSpeak(SpeakSettings.Default with { CaptureDeviceMatch = "Microphone", PushToTalkKey = key });
        var error = SettingsValidator.Validate(s);
        Assert.NotNull(error);
        Assert.Contains("speak.pushToTalk.key", error);
    }

    // ---- SpeakSettings.ApplyTo ----

    [Fact]
    public void ApplyTo_de_truong_chieu_noi_giu_truong_dung_chung()
    {
        var sp = new SpeakSettings("ja", false, "Microphone", "CABLE-A Input", Keys.F8, 300, 0f, 0);
        var shared = AppSettings.Default with { ApiKey = "k", RotateAfterSeconds = 300, Speak = sp };

        var r = sp.ApplyTo(shared);

        Assert.Equal("ja", r.TargetLanguageCode);
        Assert.False(r.EchoTargetLanguage);
        Assert.Equal("Microphone", r.CaptureDeviceMatch);
        Assert.Equal("CABLE-A Input", r.OutputDeviceMatch);
        Assert.Equal(0f, r.GateThreshold);
        Assert.Equal(0, r.GateHangoverMs);

        Assert.Equal("k", r.ApiKey);
        Assert.Equal(shared.Model, r.Model);
        Assert.Equal(300, r.RotateAfterSeconds);
        Assert.Null(r.Speak);
    }
}
