using VirtualMicTts.Config;
using VirtualMicTts.Input;
using Xunit;

namespace VirtualMicTts.Tests;

public class SettingsLoaderTests
{
    private const string HopLe = """
    {
      "triggerHotkey": "Ctrl+Alt+S",
      "output": {
        "deviceMatch": "CABLE Input",
        "monitor": { "enabled": true, "deviceMatch": "", "volume": 0.6 }
      },
      "tts": { "voice": "Microsoft Zira Desktop", "rate": 0, "volume": 100 },
      "remoteHotkey": {
        "enabled": true, "keys": "RAlt", "mode": "toggle",
        "preDelayMs": 150, "postDelayMs": 250
      },
      "text": { "maxChars": 2000 }
    }
    """;

    [Fact]
    public void Load_JsonHopLe_DocDungMoiGiaTri()
    {
        var result = SettingsLoader.Load(HopLe);

        Assert.Null(result.FatalError);
        Assert.Empty(result.Warnings);
        var s = result.Settings;
        Assert.Equal(new KeyCombo(KeyModifiers.Ctrl | KeyModifiers.Alt, VirtualKey.S), s.TriggerHotkey);
        Assert.Equal("CABLE Input", s.Output.DeviceMatch);
        Assert.True(s.Output.Monitor.Enabled);
        Assert.Equal("", s.Output.Monitor.DeviceMatch);
        Assert.Equal(0.6f, s.Output.Monitor.Volume, 3);
        Assert.Equal("Microsoft Zira Desktop", s.Tts.Voice);
        Assert.Equal(0, s.Tts.Rate);
        Assert.Equal(100, s.Tts.Volume);
        Assert.True(s.RemoteHotkey.Enabled);
        Assert.Equal(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt), s.RemoteHotkey.Keys);
        Assert.Equal(150, s.RemoteHotkey.PreDelayMs);
        Assert.Equal(250, s.RemoteHotkey.PostDelayMs);
        Assert.Equal(2000, s.Text.MaxChars);
    }

    [Fact]
    public void Load_HotkeyVaoTrungHotkeyRa_TraVeFatalError()
    {
        var json = HopLe.Replace("\"keys\": \"RAlt\"", "\"keys\": \"Ctrl+Alt+S\"");

        var result = SettingsLoader.Load(json);

        Assert.NotNull(result.FatalError);
        Assert.Contains("Ctrl+Alt+S", result.FatalError);
    }

    [Fact]
    public void Load_JsonHong_DungMacDinhVaCanhBao_KhongNemException()
    {
        var result = SettingsLoader.Load("{ day khong phai json");

        Assert.Null(result.FatalError);
        Assert.Equal(AppSettings.Defaults, result.Settings);
        Assert.Single(result.Warnings);
        Assert.Contains("sai cú pháp", result.Warnings[0]);
    }

    [Fact]
    public void Load_JsonRong_DungMacDinh()
    {
        var result = SettingsLoader.Load("   ");

        Assert.Equal(AppSettings.Defaults, result.Settings);
        Assert.Single(result.Warnings);
    }

    [Theory]
    [InlineData("\"rate\": 99", 10)]
    [InlineData("\"rate\": -99", -10)]
    public void Load_RateNgoaiKhoang_KepVeBien(string thayThe, int mongDoi)
    {
        var json = HopLe.Replace("\"rate\": 0", thayThe);

        var result = SettingsLoader.Load(json);

        Assert.Equal(mongDoi, result.Settings.Tts.Rate);
        Assert.Contains(result.Warnings, w => w.Contains("tts.rate"));
    }

    [Fact]
    public void Load_MonitorVolumeNgoaiKhoang_KepVe1()
    {
        var json = HopLe.Replace("\"volume\": 0.6", "\"volume\": 5.0");

        var result = SettingsLoader.Load(json);

        Assert.Equal(1.0f, result.Settings.Output.Monitor.Volume, 3);
        Assert.Contains(result.Warnings, w => w.Contains("monitor.volume"));
    }

    [Fact]
    public void Load_DelayAm_KepVe0()
    {
        var json = HopLe.Replace("\"preDelayMs\": 150", "\"preDelayMs\": -5");

        var result = SettingsLoader.Load(json);

        Assert.Equal(0, result.Settings.RemoteHotkey.PreDelayMs);
    }

    [Fact]
    public void Load_MaxCharsBangKhong_KepVe1()
    {
        var json = HopLe.Replace("\"maxChars\": 2000", "\"maxChars\": 0");

        var result = SettingsLoader.Load(json);

        Assert.Equal(1, result.Settings.Text.MaxChars);
    }

    [Fact]
    public void Load_ModeKhongPhaiToggle_CanhBao()
    {
        var json = HopLe.Replace("\"mode\": \"toggle\"", "\"mode\": \"hold\"");

        var result = SettingsLoader.Load(json);

        Assert.Null(result.FatalError);
        Assert.Contains(result.Warnings, w => w.Contains("mode"));
    }

    [Fact]
    public void Load_HotkeySaiCuPhap_DungMacDinhVaCanhBao()
    {
        var json = HopLe.Replace("\"triggerHotkey\": \"Ctrl+Alt+S\"", "\"triggerHotkey\": \"Ctrl+Bumbum\"");

        var result = SettingsLoader.Load(json);

        Assert.Equal(AppSettings.Defaults.TriggerHotkey, result.Settings.TriggerHotkey);
        Assert.Contains(result.Warnings, w => w.Contains("triggerHotkey"));
    }

    [Fact]
    public void Load_ThieuTruong_DungGiaTriMacDinhChoTruongDo()
    {
        var result = SettingsLoader.Load("""{ "triggerHotkey": "Ctrl+Alt+K" }""");

        Assert.Null(result.FatalError);
        Assert.Equal(new KeyCombo(KeyModifiers.Ctrl | KeyModifiers.Alt, VirtualKey.K),
                     result.Settings.TriggerHotkey);
        Assert.Equal(AppSettings.Defaults.Output, result.Settings.Output);
        Assert.Equal(AppSettings.Defaults.Text, result.Settings.Text);
    }

    [Fact]
    public void DefaultJson_ParseRaDungGiaTriMacDinh()
    {
        var result = SettingsLoader.Load(SettingsFile.DefaultJson);

        Assert.Null(result.FatalError);
        Assert.Empty(result.Warnings);
        Assert.Equal(AppSettings.Defaults, result.Settings);
    }

    [Fact]
    public void ReadOrCreate_FileChuaTonTai_TaoFileVoiMacDinh()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vmt-{Guid.NewGuid():N}.json");
        try
        {
            var result = SettingsFile.ReadOrCreate(path);

            Assert.True(File.Exists(path));
            Assert.Equal(AppSettings.Defaults, result.Settings);
            Assert.Contains(result.Warnings, w => w.Contains("Đã tạo"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void ReadOrCreate_DuongDanKhongGhiDuoc_DungMacDinhVaCanhBao_KhongNemException()
    {
        // "path" thực chất là một thư mục đã tồn tại — File.WriteAllText vào đó
        // ném UnauthorizedAccessException (không phải IOException) trên Windows.
        var path = Path.Combine(Path.GetTempPath(), $"vmt-dir-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        try
        {
            var result = SettingsFile.ReadOrCreate(path);

            Assert.Equal(AppSettings.Defaults, result.Settings);
            Assert.Null(result.FatalError);
            Assert.NotEmpty(result.Warnings);
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
    }
}
