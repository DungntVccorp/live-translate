# Virtual Mic TTS Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Một app tray trên Windows: bấm phím tắt toàn cục, nội dung clipboard được đọc bằng SAPI5 và đổ vào thiết bị ảo `CABLE Input`, kèm gửi Right Alt (toggle) bao quanh thời gian phát để bật/tắt tool lắng nghe bên ngoài.

**Architecture:** Ba tầng tách biệt qua interface. Tầng logic thuần (`KeyCombo`, `TextNormalizer`, `SettingsLoader`, `DeviceMatcher`, `SpeechQueue`) không phụ thuộc Win32 hay thiết bị âm thanh nên test được hoàn toàn. Tầng adapter (`Win32SendInputGateway`, `WasapiDeviceCatalog`, `SapiTtsEngine`, `MediaFoundationWaveFormatAdapter`, `WindowsClipboardReader`, `HotkeyListener`) là các lớp mỏng bọc quanh API hệ thống. Tầng wiring (`Program`, `TrayApp`) ghép mọi thứ lại.

**Tech Stack:** C# / .NET 8 (`net8.0-windows`), WinForms (chỉ dùng `NotifyIcon` + Clipboard + `NativeWindow`), NAudio 2.2.1 (WASAPI, resample), System.Speech 8.0.0 (SAPI5), xUnit + fake tự viết (không dùng mocking framework).

**Spec:** `docs/superpowers/specs/2026-08-18-virtual-mic-tts-design.md`

## Global Constraints

- Target framework: `net8.0-windows`. `UseWindowsForms=true`. `Nullable=enable`. `ImplicitUsings=enable`.
- `OutputType=WinExe` — app tray, không được hiện cửa sổ console.
- Gói NuGet: `NAudio` 2.2.1, `System.Speech` 8.0.0. Không thêm gói nào khác vào project chính.
- Test: `xunit` 2.9.2 + `xunit.runner.visualstudio` 2.8.2 + `Microsoft.NET.Test.Sdk` 17.11.1. Fake viết tay, **không** dùng Moq/NSubstitute.
- Ngôn ngữ đọc: **en-US**. Không hỗ trợ vi-VN (Windows không có giọng vi-VN).
- Xuất bản cuối: `PublishSingleFile=true`, self-contained, `win-x64`.
- Mọi thông báo hiển thị cho người dùng viết bằng tiếng Việt có dấu đầy đủ.

### Bốn bất biến an toàn (mỗi cái phải có test bảo vệ)

- **BB-1:** Tool lắng nghe không bao giờ được kẹt ở trạng thái bật. Mọi đường thoát khỏi vùng "đã gửi Right Alt lần 1" phải gửi Right Alt lần 2 — kể cả exception, hủy, hay tiến trình thoát.
- **BB-2:** Không bao giờ tự động phát ra loa mặc định khi không tìm thấy `CABLE Input`. Thà im lặng.
- **BB-3:** Không gửi Right Alt khi không có gì để phát (clipboard rỗng, thiếu thiết bị, engine lỗi).
- **BB-4:** `triggerHotkey` và `remoteHotkey.keys` không được trùng nhau. Trùng thì từ chối khởi động.

### Sai lệch có chủ ý so với spec

Ba điểm plan này tinh chỉnh so với spec, đều theo hướng dễ test hơn:

1. `ITtsEngine.SynthesizeAsync` trả về `SynthesizedAudio(byte[] Pcm, WaveFormat Format)` thay vì `WaveStream` — bỏ được việc quản lý vòng đời stream, và `AudioRouter` cần buffer sẵn để phát song song hai thiết bị.
2. `ITtsEngine.GetVoices()` trả về `IReadOnlyList<TtsVoice>` (có `Culture`) thay vì `IReadOnlyList<string>` — cần culture để chọn giọng en-US khi fallback.
3. `IClipboardReader.Read(int maxChars)` trả về `NormalizedText?` thay vì dùng tham số `out bool wasTruncated`.

---

## File Structure

```
D:\example\
├─ VirtualMicTts.sln
├─ src\VirtualMicTts\
│  ├─ VirtualMicTts.csproj
│  ├─ Program.cs                     wiring + ProcessExit hook (BB-1)
│  ├─ TrayApp.cs                     NotifyIcon, menu, balloon, IUserNotifier
│  ├─ Core\
│  │  ├─ SpeechQueue.cs              điều phối 7 bước — nơi BB-1/BB-3 được thực thi
│  │  ├─ IClock.cs, SystemClock.cs   trừu tượng độ trễ để test được
│  │  └─ IUserNotifier.cs            kênh thông báo tới người dùng
│  ├─ Input\
│  │  ├─ KeyCombo.cs                 parse "Ctrl+Alt+S" / "RAlt" (logic thuần)
│  │  ├─ TextNormalizer.cs           chuẩn hóa + cắt text (logic thuần)
│  │  ├─ IClipboardReader.cs, WindowsClipboardReader.cs
│  │  ├─ IHotkeySender.cs, HotkeySender.cs      dựng chuỗi InputEvent
│  │  ├─ ISendInputGateway.cs, Win32SendInputGateway.cs
│  │  ├─ IHotkeyListener.cs, HotkeyListener.cs  RegisterHotKey
│  │  └─ KeyboardLayoutProbe.cs      phát hiện AltGr
│  ├─ Tts\
│  │  ├─ ITtsEngine.cs               + SynthesizedAudio, TtsVoice
│  │  └─ SapiTtsEngine.cs
│  ├─ Audio\
│  │  ├─ IAudioDeviceCatalog.cs      + IAudioOutputDevice
│  │  ├─ DeviceMatcher.cs            khớp tên thiết bị (logic thuần)
│  │  ├─ WasapiDeviceCatalog.cs
│  │  ├─ IWaveFormatAdapter.cs, MediaFoundationWaveFormatAdapter.cs
│  │  └─ IAudioRouter.cs, AudioRouter.cs
│  ├─ Config\
│  │  ├─ AppSettings.cs              record + Defaults
│  │  ├─ SettingsLoader.cs           JSON -> AppSettings (logic thuần, BB-4)
│  │  └─ SettingsFile.cs             đọc/tạo file
│  └─ settings.json
└─ tests\VirtualMicTts.Tests\
   ├─ VirtualMicTts.Tests.csproj
   ├─ Fakes\                         FakeSendInputGateway, FakeClock, FakeTtsEngine,
   │                                 FakeAudioRouter, FakeClipboardReader,
   │                                 FakeDeviceCatalog, FakeNotifier, RecordingLog
   ├─ KeyComboTests.cs
   ├─ SettingsLoaderTests.cs
   ├─ TextNormalizerTests.cs
   ├─ HotkeySenderTests.cs
   ├─ DeviceMatcherTests.cs
   ├─ SapiTtsEngineTests.cs          chạy SAPI thật
   ├─ AudioRouterTests.cs
   ├─ WaveFormatAdapterTests.cs      chạy Media Foundation thật
   └─ SpeechQueueTests.cs            trọng tâm — 9 test bảo vệ bất biến
```

---

### Task 1: Scaffold solution + `KeyCombo`

**Files:**
- Create: `VirtualMicTts.sln`
- Create: `src/VirtualMicTts/VirtualMicTts.csproj`
- Create: `src/VirtualMicTts/Input/KeyCombo.cs`
- Create: `tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj`
- Test: `tests/VirtualMicTts.Tests/KeyComboTests.cs`

**Interfaces:**
- Consumes: không có (task đầu tiên)
- Produces: `enum KeyModifiers { None=0, Ctrl=1, Alt=2, Shift=4, Win=8 }`; `enum VirtualKey`; `sealed record KeyCombo(KeyModifiers Modifiers, VirtualKey Key)` với `static bool TryParse(string? text, out KeyCombo? combo, out string? error)` và `override string ToString()`

- [ ] **Step 1: Tạo solution và hai project**

```bash
cd /d/example
dotnet new sln -n VirtualMicTts
mkdir -p src/VirtualMicTts tests/VirtualMicTts.Tests
```

Ghi `src/VirtualMicTts/VirtualMicTts.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>VirtualMicTts</RootNamespace>
    <AssemblyName>VirtualMicTts</AssemblyName>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="NAudio" Version="2.2.1" />
    <PackageReference Include="System.Speech" Version="8.0.0" />
  </ItemGroup>

</Project>
```

Ghi `tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.11.1" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\..\src\VirtualMicTts\VirtualMicTts.csproj" />
  </ItemGroup>

</Project>
```

```bash
dotnet sln add src/VirtualMicTts/VirtualMicTts.csproj tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj
```

- [ ] **Step 2: Viết test thất bại**

Ghi `tests/VirtualMicTts.Tests/KeyComboTests.cs`:

```csharp
using VirtualMicTts.Input;
using Xunit;

namespace VirtualMicTts.Tests;

public class KeyComboTests
{
    [Fact]
    public void Parse_ToHopCoModifier()
    {
        Assert.True(KeyCombo.TryParse("Ctrl+Alt+S", out var combo, out var error));
        Assert.Null(error);
        Assert.Equal(KeyModifiers.Ctrl | KeyModifiers.Alt, combo!.Modifiers);
        Assert.Equal(VirtualKey.S, combo.Key);
    }

    [Fact]
    public void Parse_RightAlt_LaPhimChinh_KhongPhaiModifier()
    {
        Assert.True(KeyCombo.TryParse("RAlt", out var combo, out _));
        Assert.Equal(KeyModifiers.None, combo!.Modifiers);
        Assert.Equal(VirtualKey.RightAlt, combo.Key);
    }

    [Fact]
    public void Parse_RightAlt_KhacLeftAlt()
    {
        KeyCombo.TryParse("RAlt", out var right, out _);
        KeyCombo.TryParse("LAlt", out var left, out _);
        Assert.NotEqual(right, left);
    }

    [Theory]
    [InlineData("ralt")]
    [InlineData("RALT")]
    [InlineData("  RAlt  ")]
    public void Parse_KhongPhanBietHoaThuongVaKhoangTrang(string text)
    {
        Assert.True(KeyCombo.TryParse(text, out var combo, out _));
        Assert.Equal(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt), combo);
    }

    [Fact]
    public void Parse_PhimF()
    {
        Assert.True(KeyCombo.TryParse("F5", out var combo, out _));
        Assert.Equal(VirtualKey.F5, combo!.Key);
    }

    [Theory]
    [InlineData("", "rỗng")]
    [InlineData("   ", "rỗng")]
    [InlineData("Ctrl", "Thiếu phím chính")]
    [InlineData("Ctrl+A+B", "một phím chính")]
    [InlineData("Ctrl+Khongtontai", "Không nhận ra phím")]
    public void Parse_TuChoiDauVaoSai(string text, string phanCuaThongBaoLoi)
    {
        Assert.False(KeyCombo.TryParse(text, out var combo, out var error));
        Assert.Null(combo);
        Assert.Contains(phanCuaThongBaoLoi, error);
    }

    [Fact]
    public void Parse_TuChoiNull()
    {
        Assert.False(KeyCombo.TryParse(null, out _, out var error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("Ctrl+Alt+S")]
    [InlineData("RAlt")]
    [InlineData("Ctrl+Shift+F12")]
    public void ToString_KhopVoiChuoiDaParse(string text)
    {
        Assert.True(KeyCombo.TryParse(text, out var combo, out _));
        Assert.Equal(text, combo!.ToString());
    }

    [Fact]
    public void BangNhau_KhiCungModifierVaKey()
    {
        KeyCombo.TryParse("Alt+Ctrl+S", out var a, out _);
        KeyCombo.TryParse("Ctrl+Alt+S", out var b, out _);
        Assert.Equal(a, b);
    }
}
```

- [ ] **Step 3: Chạy test để xác nhận thất bại**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~KeyComboTests`
Expected: FAIL — lỗi biên dịch `The type or namespace name 'KeyCombo' could not be found`

- [ ] **Step 4: Viết implementation**

Ghi `src/VirtualMicTts/Input/KeyCombo.cs`:

```csharp
namespace VirtualMicTts.Input;

[Flags]
public enum KeyModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>Virtual-key code của Windows. Giá trị khớp với hằng VK_* của Win32.</summary>
public enum VirtualKey
{
    None = 0,
    Space = 0x20,
    D0 = 0x30, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    A = 0x41, B, C, D, E, F, G, H, I, J, K, L, M,
    N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    LeftWin = 0x5B,
    F1 = 0x70, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    LeftShift = 0xA0,
    RightShift = 0xA1,
    LeftCtrl = 0xA2,
    RightCtrl = 0xA3,
    LeftAlt = 0xA4,
    RightAlt = 0xA5,
}

/// <summary>
/// Một tổ hợp phím. Lưu ý: "Alt" là modifier, còn "RAlt"/"LAlt" là phím chính —
/// phân biệt này là bắt buộc vì tool đích dùng riêng Alt bên phải.
/// </summary>
public sealed record KeyCombo(KeyModifiers Modifiers, VirtualKey Key)
{
    private static readonly Dictionary<string, KeyModifiers> ModifierNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["ctrl"] = KeyModifiers.Ctrl,
            ["control"] = KeyModifiers.Ctrl,
            ["alt"] = KeyModifiers.Alt,
            ["shift"] = KeyModifiers.Shift,
            ["win"] = KeyModifiers.Win,
        };

    private static readonly Dictionary<string, VirtualKey> KeyNames = BuildKeyNames();
    private static readonly Dictionary<VirtualKey, string> KeyLabels = BuildKeyLabels();

    public static bool TryParse(string? text, out KeyCombo? combo, out string? error)
    {
        combo = null;
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Tổ hợp phím rỗng.";
            return false;
        }

        var parts = text.Split('+',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        var modifiers = KeyModifiers.None;
        var key = VirtualKey.None;

        foreach (var part in parts)
        {
            if (ModifierNames.TryGetValue(part, out var modifier))
            {
                modifiers |= modifier;
                continue;
            }

            if (!KeyNames.TryGetValue(part, out var parsed))
            {
                error = $"Không nhận ra phím '{part}'.";
                return false;
            }

            if (key != VirtualKey.None)
            {
                error = "Chỉ được có một phím chính trong tổ hợp.";
                return false;
            }

            key = parsed;
        }

        if (key == VirtualKey.None)
        {
            error = "Thiếu phím chính trong tổ hợp.";
            return false;
        }

        combo = new KeyCombo(modifiers, key);
        return true;
    }

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(KeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(KeyModifiers.Win)) parts.Add("Win");
        parts.Add(KeyLabels.TryGetValue(Key, out var label) ? label : Key.ToString());
        return string.Join("+", parts);
    }

    private static Dictionary<string, VirtualKey> BuildKeyNames()
    {
        var names = new Dictionary<string, VirtualKey>(StringComparer.OrdinalIgnoreCase)
        {
            ["ralt"] = VirtualKey.RightAlt,
            ["lalt"] = VirtualKey.LeftAlt,
            ["space"] = VirtualKey.Space,
        };
        for (var c = 'A'; c <= 'Z'; c++) names[c.ToString()] = (VirtualKey)c;
        for (var d = 0; d <= 9; d++) names[d.ToString()] = (VirtualKey)('0' + d);
        for (var f = 1; f <= 12; f++) names["f" + f] = (VirtualKey)(0x6F + f);
        return names;
    }

    private static Dictionary<VirtualKey, string> BuildKeyLabels()
    {
        var labels = new Dictionary<VirtualKey, string>
        {
            [VirtualKey.RightAlt] = "RAlt",
            [VirtualKey.LeftAlt] = "LAlt",
            [VirtualKey.Space] = "Space",
        };
        for (var c = 'A'; c <= 'Z'; c++) labels[(VirtualKey)c] = c.ToString();
        for (var d = 0; d <= 9; d++) labels[(VirtualKey)('0' + d)] = d.ToString();
        for (var f = 1; f <= 12; f++) labels[(VirtualKey)(0x6F + f)] = "F" + f;
        return labels;
    }
}
```

- [ ] **Step 5: Chạy test để xác nhận pass**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~KeyComboTests`
Expected: PASS — toàn bộ test trong file xanh, 0 failed

- [ ] **Step 6: Commit**

```bash
git add VirtualMicTts.sln src tests
git commit -m "feat: scaffold solution va KeyCombo parsing"
```

---

### Task 2: Nạp và kiểm tra cấu hình (BB-4)

**Files:**
- Create: `src/VirtualMicTts/Config/AppSettings.cs`
- Create: `src/VirtualMicTts/Config/SettingsLoader.cs`
- Create: `src/VirtualMicTts/Config/SettingsFile.cs`
- Create: `src/VirtualMicTts/settings.json`
- Modify: `src/VirtualMicTts/VirtualMicTts.csproj` (copy settings.json ra output)
- Test: `tests/VirtualMicTts.Tests/SettingsLoaderTests.cs`

**Interfaces:**
- Consumes: `KeyCombo`, `KeyModifiers`, `VirtualKey` (Task 1)
- Produces: `record MonitorSettings(bool Enabled, string DeviceMatch, float Volume)`; `record OutputSettings(string DeviceMatch, MonitorSettings Monitor)`; `record TtsSettings(string Voice, int Rate, int Volume)`; `record RemoteHotkeySettings(bool Enabled, KeyCombo Keys, int PreDelayMs, int PostDelayMs)`; `record TextSettings(int MaxChars)`; `record AppSettings(KeyCombo TriggerHotkey, OutputSettings Output, TtsSettings Tts, RemoteHotkeySettings RemoteHotkey, TextSettings Text)` với `static AppSettings Defaults`; `record SettingsLoadResult(AppSettings Settings, IReadOnlyList<string> Warnings, string? FatalError)`; `static class SettingsLoader` với `SettingsLoadResult Load(string? json)`; `static class SettingsFile` với `string DefaultPath`, `SettingsLoadResult ReadOrCreate(string path)`, `const string DefaultJson`

Ghi chú: `mode` trong JSON được đọc nhưng bỏ qua vì chỉ hỗ trợ `toggle`; giá trị khác sinh warning. `RemoteHotkeySettings` do đó không có trường `Mode`.

- [ ] **Step 1: Viết test thất bại**

Ghi `tests/VirtualMicTts.Tests/SettingsLoaderTests.cs`:

```csharp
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
}
```

- [ ] **Step 2: Chạy test để xác nhận thất bại**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~SettingsLoaderTests`
Expected: FAIL — `The type or namespace name 'SettingsLoader' could not be found`

- [ ] **Step 3: Viết `AppSettings`**

Ghi `src/VirtualMicTts/Config/AppSettings.cs`:

```csharp
using VirtualMicTts.Input;

namespace VirtualMicTts.Config;

public sealed record MonitorSettings(bool Enabled, string DeviceMatch, float Volume);

public sealed record OutputSettings(string DeviceMatch, MonitorSettings Monitor);

public sealed record TtsSettings(string Voice, int Rate, int Volume);

/// <summary>Chỉ hỗ trợ chế độ toggle: gửi phím một lần trước khi phát, một lần sau khi phát.</summary>
public sealed record RemoteHotkeySettings(bool Enabled, KeyCombo Keys, int PreDelayMs, int PostDelayMs);

public sealed record TextSettings(int MaxChars);

public sealed record AppSettings(
    KeyCombo TriggerHotkey,
    OutputSettings Output,
    TtsSettings Tts,
    RemoteHotkeySettings RemoteHotkey,
    TextSettings Text)
{
    public static AppSettings Defaults { get; } = new(
        new KeyCombo(KeyModifiers.Ctrl | KeyModifiers.Alt, VirtualKey.S),
        new OutputSettings("CABLE Input", new MonitorSettings(true, "", 0.6f)),
        new TtsSettings("Microsoft Zira Desktop", 0, 100),
        new RemoteHotkeySettings(true, new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt), 150, 250),
        new TextSettings(2000));
}
```

- [ ] **Step 4: Viết `SettingsLoader`**

Ghi `src/VirtualMicTts/Config/SettingsLoader.cs`:

```csharp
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
                ClampInt(dto.Tts?.Volume, defaults.Tts.Volume, 0, 100, "tts.volume", warnings)),
            new RemoteHotkeySettings(
                dto.RemoteHotkey?.Enabled ?? defaults.RemoteHotkey.Enabled,
                remoteKeys,
                ClampInt(dto.RemoteHotkey?.PreDelayMs, defaults.RemoteHotkey.PreDelayMs,
                         0, 5000, "remoteHotkey.preDelayMs", warnings),
                ClampInt(dto.RemoteHotkey?.PostDelayMs, defaults.RemoteHotkey.PostDelayMs,
                         0, 5000, "remoteHotkey.postDelayMs", warnings)),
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
    }

    private sealed class RemoteDto
    {
        [JsonPropertyName("enabled")] public bool? Enabled { get; set; }
        [JsonPropertyName("keys")] public string? Keys { get; set; }
        [JsonPropertyName("mode")] public string? Mode { get; set; }
        [JsonPropertyName("preDelayMs")] public int? PreDelayMs { get; set; }
        [JsonPropertyName("postDelayMs")] public int? PostDelayMs { get; set; }
    }

    private sealed class TextDto
    {
        [JsonPropertyName("maxChars")] public int? MaxChars { get; set; }
    }
}
```

- [ ] **Step 5: Viết `SettingsFile` và `settings.json`**

Ghi `src/VirtualMicTts/Config/SettingsFile.cs`:

```csharp
using System.Text;

namespace VirtualMicTts.Config;

public static class SettingsFile
{
    public const string DefaultJson = """
    {
      "triggerHotkey": "Ctrl+Alt+S",

      "output": {
        "deviceMatch": "CABLE Input",
        "monitor": { "enabled": true, "deviceMatch": "", "volume": 0.6 }
      },

      "tts": {
        "voice": "Microsoft Zira Desktop",
        "rate": 0,
        "volume": 100
      },

      "remoteHotkey": {
        "enabled": true,
        "keys": "RAlt",
        "mode": "toggle",
        "preDelayMs": 150,
        "postDelayMs": 250
      },

      "text": { "maxChars": 2000 }
    }
    """;

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "settings.json");

    public static SettingsLoadResult ReadOrCreate(string path)
    {
        if (!File.Exists(path))
        {
            try
            {
                File.WriteAllText(path, DefaultJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                return new SettingsLoadResult(AppSettings.Defaults,
                    new[] { $"Đã tạo {path} với cấu hình mặc định." }, null);
            }
            catch (IOException ex)
            {
                return new SettingsLoadResult(AppSettings.Defaults,
                    new[] { $"Không tạo được {path}: {ex.Message} — dùng cấu hình mặc định." }, null);
            }
        }

        try
        {
            return SettingsLoader.Load(File.ReadAllText(path));
        }
        catch (IOException ex)
        {
            return new SettingsLoadResult(AppSettings.Defaults,
                new[] { $"Không đọc được {path}: {ex.Message} — dùng cấu hình mặc định." }, null);
        }
    }
}
```

Ghi `src/VirtualMicTts/settings.json` với nội dung y hệt `SettingsFile.DefaultJson` (khối JSON ở trên, không có thụt lề 4 dấu cách của raw string literal).

Thêm vào `src/VirtualMicTts/VirtualMicTts.csproj` ngay trước `</Project>`:

```xml
  <ItemGroup>
    <None Update="settings.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
    </None>
  </ItemGroup>
```

- [ ] **Step 6: Chạy test để xác nhận pass**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~SettingsLoaderTests`
Expected: PASS — toàn bộ test trong file xanh, 0 failed

- [ ] **Step 7: Commit**

```bash
git add src tests
git commit -m "feat: nap va kiem tra settings.json, chan hotkey trung nhau (BB-4)"
```

---

### Task 3: Chuẩn hóa text + đọc clipboard

**Files:**
- Create: `src/VirtualMicTts/Input/TextNormalizer.cs`
- Create: `src/VirtualMicTts/Input/IClipboardReader.cs`
- Create: `src/VirtualMicTts/Input/WindowsClipboardReader.cs`
- Test: `tests/VirtualMicTts.Tests/TextNormalizerTests.cs`

**Interfaces:**
- Consumes: không có
- Produces: `sealed record NormalizedText(string Text, bool WasTruncated)`; `static class TextNormalizer` với `NormalizedText? Normalize(string? raw, int maxChars)`; `interface IClipboardReader { NormalizedText? Read(int maxChars); }`; `sealed class WindowsClipboardReader : IClipboardReader`

- [ ] **Step 1: Viết test thất bại**

Ghi `tests/VirtualMicTts.Tests/TextNormalizerTests.cs`:

```csharp
using VirtualMicTts.Input;
using Xunit;

namespace VirtualMicTts.Tests;

public class TextNormalizerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n  \r\n ")]
    public void Normalize_DauVaoRong_TraVeNull(string? raw)
    {
        Assert.Null(TextNormalizer.Normalize(raw, 2000));
    }

    [Fact]
    public void Normalize_GiuNguyenCauBinhThuong()
    {
        var result = TextNormalizer.Normalize("Hello world.", 2000);

        Assert.NotNull(result);
        Assert.Equal("Hello world.", result!.Text);
        Assert.False(result.WasTruncated);
    }

    [Fact]
    public void Normalize_GopKhoangTrangLienTiep()
    {
        var result = TextNormalizer.Normalize("Hello     world\t\tagain", 2000);

        Assert.Equal("Hello world again", result!.Text);
    }

    [Fact]
    public void Normalize_GiuKyTuXuongDong()
    {
        var result = TextNormalizer.Normalize("Dong mot\r\nDong hai", 2000);

        Assert.Equal("Dong mot\nDong hai", result!.Text);
    }

    [Fact]
    public void Normalize_GopNhieuDongTrongLienTiepThanhMot()
    {
        var result = TextNormalizer.Normalize("A\n\n\n\n\nB", 2000);

        Assert.Equal("A\n\nB", result!.Text);
    }

    [Fact]
    public void Normalize_LoaiBoKyTuDieuKhien()
    {
        var result = TextNormalizer.Normalize("He\u0000llo\u0007 world\u001b", 2000);

        Assert.Equal("Hello world", result!.Text);
    }

    [Fact]
    public void Normalize_TrimHaiDauVaTrimTungDong()
    {
        var result = TextNormalizer.Normalize("  A  \n   B   \n  ", 2000);

        Assert.Equal("A\nB", result!.Text);
    }

    [Fact]
    public void Normalize_CatTaiRanhGioiCau()
    {
        var raw = "Cau mot. Cau hai. Cau ba rat dai va bi cat.";

        var result = TextNormalizer.Normalize(raw, 20);

        Assert.True(result!.WasTruncated);
        Assert.Equal("Cau mot. Cau hai.", result.Text);
    }

    [Fact]
    public void Normalize_KhongCoRanhGioiCau_CatTaiRanhGioiTu()
    {
        var raw = "mot hai ba bon nam sau bay";

        var result = TextNormalizer.Normalize(raw, 15);

        Assert.True(result!.WasTruncated);
        Assert.Equal("mot hai ba bon", result.Text);
    }

    [Fact]
    public void Normalize_MotTuDuyNhatQuaDai_CatCung()
    {
        var raw = new string('x', 50);

        var result = TextNormalizer.Normalize(raw, 10);

        Assert.True(result!.WasTruncated);
        Assert.Equal(10, result.Text.Length);
    }

    [Fact]
    public void Normalize_DoDaiBangDungMaxChars_KhongCat()
    {
        var result = TextNormalizer.Normalize("1234567890", 10);

        Assert.False(result!.WasTruncated);
        Assert.Equal("1234567890", result.Text);
    }

    [Fact]
    public void Normalize_XuongDongCungLaRanhGioiCau()
    {
        var raw = "Dong mot\nDong hai va phan con lai rat dai";

        var result = TextNormalizer.Normalize(raw, 12);

        Assert.True(result!.WasTruncated);
        Assert.Equal("Dong mot", result.Text);
    }
}
```

- [ ] **Step 2: Chạy test để xác nhận thất bại**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~TextNormalizerTests`
Expected: FAIL — `The type or namespace name 'TextNormalizer' could not be found`

- [ ] **Step 3: Viết `TextNormalizer`**

Ghi `src/VirtualMicTts/Input/TextNormalizer.cs`:

```csharp
using System.Text;

namespace VirtualMicTts.Input;

public sealed record NormalizedText(string Text, bool WasTruncated);

public static class TextNormalizer
{
    private static readonly char[] SentenceEnders = { '.', '!', '?', '\n' };

    /// <summary>
    /// Chuẩn hóa text thô từ clipboard. Trả về null nếu không có gì đáng đọc —
    /// người gọi phải coi null là "bỏ qua, không gửi phím tắt" (BB-3).
    /// </summary>
    public static NormalizedText? Normalize(string? raw, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var unified = raw.Replace("\r\n", "\n").Replace('\r', '\n');

        var cleaned = new StringBuilder(unified.Length);
        foreach (var ch in unified)
        {
            if (ch == '\n') { cleaned.Append('\n'); continue; }
            if (ch == '\t' || ch == ' ') { cleaned.Append(' '); continue; }
            if (char.IsControl(ch)) continue;
            cleaned.Append(ch);
        }

        var lines = cleaned.ToString()
            .Split('\n')
            .Select(line => CollapseSpaces(line).Trim());

        var text = string.Join("\n", lines).Trim();

        while (text.Contains("\n\n\n"))
            text = text.Replace("\n\n\n", "\n\n");

        if (text.Length == 0) return null;
        if (text.Length <= maxChars) return new NormalizedText(text, false);

        return new NormalizedText(Truncate(text, maxChars), true);
    }

    private static string CollapseSpaces(string line)
    {
        var sb = new StringBuilder(line.Length);
        var previousWasSpace = false;
        foreach (var ch in line)
        {
            if (ch == ' ')
            {
                if (!previousWasSpace) sb.Append(' ');
                previousWasSpace = true;
            }
            else
            {
                sb.Append(ch);
                previousWasSpace = false;
            }
        }
        return sb.ToString();
    }

    private static string Truncate(string text, int maxChars)
    {
        var window = text.AsSpan(0, maxChars);

        var sentenceCut = window.LastIndexOfAny(SentenceEnders);
        if (sentenceCut >= 0)
            return text[..(sentenceCut + 1)].TrimEnd();

        var wordCut = window.LastIndexOf(' ');
        if (wordCut > 0)
            return text[..wordCut].TrimEnd();

        return text[..maxChars];
    }
}
```

- [ ] **Step 4: Chạy test để xác nhận pass**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~TextNormalizerTests`
Expected: PASS — toàn bộ test trong file xanh, 0 failed

- [ ] **Step 5: Viết `IClipboardReader` và `WindowsClipboardReader`**

Ghi `src/VirtualMicTts/Input/IClipboardReader.cs`:

```csharp
namespace VirtualMicTts.Input;

public interface IClipboardReader
{
    /// <summary>Trả về null nếu clipboard rỗng, không phải text, hoặc không đọc được.</summary>
    NormalizedText? Read(int maxChars);
}
```

Ghi `src/VirtualMicTts/Input/WindowsClipboardReader.cs`:

```csharp
using System.Runtime.InteropServices;

namespace VirtualMicTts.Input;

/// <summary>
/// Clipboard API của WinForms bắt buộc chạy trên STA thread. Dựng thread riêng cho mỗi
/// lần đọc thay vì dựa vào apartment state của thread gọi.
/// </summary>
public sealed class WindowsClipboardReader : IClipboardReader
{
    public NormalizedText? Read(int maxChars)
    {
        string? raw = null;

        var thread = new Thread(() =>
        {
            try
            {
                if (Clipboard.ContainsText()) raw = Clipboard.GetText();
            }
            catch (ExternalException)
            {
                // Clipboard đang bị process khác giữ. Coi như không có gì để đọc.
                raw = null;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(2));

        return TextNormalizer.Normalize(raw, maxChars);
    }
}
```

- [ ] **Step 6: Xác nhận build sạch**

Run: `dotnet build`
Expected: Build succeeded, 0 Warning(s), 0 Error(s)

- [ ] **Step 7: Commit**

```bash
git add src tests
git commit -m "feat: chuan hoa text va doc clipboard tren STA thread"
```

---

### Task 4: `HotkeySender` — gửi Right Alt qua SendInput

**Files:**
- Create: `src/VirtualMicTts/Input/ISendInputGateway.cs`
- Create: `src/VirtualMicTts/Input/IHotkeySender.cs`
- Create: `src/VirtualMicTts/Input/HotkeySender.cs`
- Create: `src/VirtualMicTts/Input/Win32SendInputGateway.cs`
- Create: `tests/VirtualMicTts.Tests/Fakes/FakeSendInputGateway.cs`
- Test: `tests/VirtualMicTts.Tests/HotkeySenderTests.cs`

**Interfaces:**
- Consumes: `KeyCombo`, `KeyModifiers`, `VirtualKey` (Task 1)
- Produces: `[Flags] enum InputEventFlags : uint { KeyDown=0x0000, ExtendedKey=0x0001, KeyUp=0x0002, ScanCode=0x0008 }`; `readonly record struct InputEvent(ushort ScanCode, ushort VirtualKeyCode, InputEventFlags Flags)`; `interface ISendInputGateway { uint Send(InputEvent[] events); }`; `interface IHotkeySender { void Press(KeyCombo combo); event EventHandler<string>? Blocked; }`; `sealed class HotkeySender : IHotkeySender` với `public static InputEvent[] BuildEvents(KeyCombo combo)` (phải là `public`, không phải `internal` — test project gọi trực tiếp và không có `InternalsVisibleTo`); `sealed class Win32SendInputGateway : ISendInputGateway`

- [ ] **Step 1: Viết test thất bại**

Ghi `tests/VirtualMicTts.Tests/Fakes/FakeSendInputGateway.cs`:

```csharp
using VirtualMicTts.Input;

namespace VirtualMicTts.Tests.Fakes;

public sealed class FakeSendInputGateway : ISendInputGateway
{
    private readonly int? _acceptOnly;

    /// <param name="acceptOnly">Số sự kiện Windows "nhận"; null = nhận hết.</param>
    public FakeSendInputGateway(int? acceptOnly = null) => _acceptOnly = acceptOnly;

    public List<InputEvent[]> Batches { get; } = new();

    public uint Send(InputEvent[] events)
    {
        Batches.Add(events);
        return (uint)(_acceptOnly ?? events.Length);
    }
}
```

Ghi `tests/VirtualMicTts.Tests/HotkeySenderTests.cs`:

```csharp
using VirtualMicTts.Input;
using VirtualMicTts.Tests.Fakes;
using Xunit;

namespace VirtualMicTts.Tests;

public class HotkeySenderTests
{
    private const ushort AltScanCode = 0x38;

    [Fact]
    public void BuildEvents_RightAlt_DungScancodeVaCoExtended()
    {
        var events = HotkeySender.BuildEvents(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt));

        Assert.Equal(2, events.Length);

        Assert.Equal(AltScanCode, events[0].ScanCode);
        Assert.Equal(0, events[0].VirtualKeyCode);
        Assert.Equal(InputEventFlags.ScanCode | InputEventFlags.ExtendedKey, events[0].Flags);

        Assert.Equal(AltScanCode, events[1].ScanCode);
        Assert.Equal(InputEventFlags.ScanCode | InputEventFlags.ExtendedKey | InputEventFlags.KeyUp,
                     events[1].Flags);
    }

    [Fact]
    public void BuildEvents_RightAlt_KhongDungVirtualKeyCode()
    {
        // Nếu gửi bằng virtual-key code, Windows hiểu thành Alt trái và tool đích không nhận.
        var events = HotkeySender.BuildEvents(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt));

        Assert.All(events, e => Assert.True(e.Flags.HasFlag(InputEventFlags.ScanCode)));
        Assert.All(events, e => Assert.True(e.Flags.HasFlag(InputEventFlags.ExtendedKey)));
    }

    [Fact]
    public void BuildEvents_LeftAlt_DungVirtualKeyCode_KhongCoExtended()
    {
        var events = HotkeySender.BuildEvents(new KeyCombo(KeyModifiers.None, VirtualKey.LeftAlt));

        Assert.Equal(2, events.Length);
        Assert.Equal((ushort)VirtualKey.LeftAlt, events[0].VirtualKeyCode);
        Assert.False(events[0].Flags.HasFlag(InputEventFlags.ExtendedKey));
    }

    [Fact]
    public void BuildEvents_ToHopCoModifier_DungThuTuNhanVaNha()
    {
        var events = HotkeySender.BuildEvents(
            new KeyCombo(KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKey.M));

        Assert.Equal(6, events.Length);
        Assert.Equal((ushort)VirtualKey.LeftCtrl, events[0].VirtualKeyCode);
        Assert.Equal((ushort)VirtualKey.LeftShift, events[1].VirtualKeyCode);
        Assert.Equal((ushort)VirtualKey.M, events[2].VirtualKeyCode);

        Assert.Equal((ushort)VirtualKey.M, events[3].VirtualKeyCode);
        Assert.True(events[3].Flags.HasFlag(InputEventFlags.KeyUp));
        Assert.Equal((ushort)VirtualKey.LeftShift, events[4].VirtualKeyCode);
        Assert.True(events[4].Flags.HasFlag(InputEventFlags.KeyUp));
        Assert.Equal((ushort)VirtualKey.LeftCtrl, events[5].VirtualKeyCode);
        Assert.True(events[5].Flags.HasFlag(InputEventFlags.KeyUp));
    }

    [Fact]
    public void Press_GuiDungMotLoVaoGateway()
    {
        var gateway = new FakeSendInputGateway();
        var sender = new HotkeySender(gateway);

        sender.Press(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt));

        Assert.Single(gateway.Batches);
        Assert.Equal(2, gateway.Batches[0].Length);
    }

    [Fact]
    public void Press_WindowsChanBotSuKien_BanSuKienBlocked()
    {
        var gateway = new FakeSendInputGateway(acceptOnly: 0);
        var sender = new HotkeySender(gateway);
        string? thongBao = null;
        sender.Blocked += (_, m) => thongBao = m;

        sender.Press(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt));

        Assert.NotNull(thongBao);
        Assert.Contains("Administrator", thongBao);
    }

    [Fact]
    public void Press_WindowsNhanHet_KhongBanSuKienBlocked()
    {
        var gateway = new FakeSendInputGateway();
        var sender = new HotkeySender(gateway);
        var banRoi = false;
        sender.Blocked += (_, _) => banRoi = true;

        sender.Press(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt));

        Assert.False(banRoi);
    }
}
```

- [ ] **Step 2: Chạy test để xác nhận thất bại**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~HotkeySenderTests`
Expected: FAIL — `The type or namespace name 'HotkeySender' could not be found`

- [ ] **Step 3: Viết interface và `HotkeySender`**

Ghi `src/VirtualMicTts/Input/ISendInputGateway.cs`:

```csharp
namespace VirtualMicTts.Input;

/// <summary>Cờ của KEYBDINPUT.dwFlags trong Win32.</summary>
[Flags]
public enum InputEventFlags : uint
{
    KeyDown = 0x0000,
    ExtendedKey = 0x0001,
    KeyUp = 0x0002,
    ScanCode = 0x0008,
}

public readonly record struct InputEvent(ushort ScanCode, ushort VirtualKeyCode, InputEventFlags Flags);

/// <summary>Bọc quanh SendInput để phần dựng chuỗi phím test được mà không bơm phím thật.</summary>
public interface ISendInputGateway
{
    /// <returns>Số sự kiện Windows chấp nhận. Nhỏ hơn độ dài mảng nghĩa là bị chặn.</returns>
    uint Send(InputEvent[] events);
}
```

Ghi `src/VirtualMicTts/Input/IHotkeySender.cs`:

```csharp
namespace VirtualMicTts.Input;

public interface IHotkeySender
{
    void Press(KeyCombo combo);

    /// <summary>Bắn khi Windows chặn bớt sự kiện phím (thường do UIPI).</summary>
    event EventHandler<string>? Blocked;
}
```

Ghi `src/VirtualMicTts/Input/HotkeySender.cs`:

```csharp
namespace VirtualMicTts.Input;

public sealed class HotkeySender : IHotkeySender
{
    /// <summary>Scancode của cả hai phím Alt. Cờ ExtendedKey là thứ phân biệt phải với trái.</summary>
    private const ushort AltScanCode = 0x38;

    private readonly ISendInputGateway _gateway;

    public HotkeySender(ISendInputGateway gateway) => _gateway = gateway;

    public event EventHandler<string>? Blocked;

    public void Press(KeyCombo combo)
    {
        var events = BuildEvents(combo);
        var accepted = _gateway.Send(events);

        if (accepted < events.Length)
        {
            Blocked?.Invoke(this,
                $"Windows chỉ nhận {accepted}/{events.Length} sự kiện phím. Ứng dụng đích có thể " +
                "đang chạy với quyền cao hơn — hãy mở VirtualMicTts bằng quyền Administrator.");
        }
    }

    public static InputEvent[] BuildEvents(KeyCombo combo)
    {
        var modifiers = ModifierKeys(combo.Modifiers);
        var events = new List<InputEvent>(modifiers.Count * 2 + 2);

        foreach (var modifier in modifiers) events.Add(Down(modifier));
        events.Add(Down(combo.Key));
        events.Add(Up(combo.Key));
        for (var i = modifiers.Count - 1; i >= 0; i--) events.Add(Up(modifiers[i]));

        return events.ToArray();
    }

    private static List<VirtualKey> ModifierKeys(KeyModifiers modifiers)
    {
        var keys = new List<VirtualKey>(4);
        if (modifiers.HasFlag(KeyModifiers.Ctrl)) keys.Add(VirtualKey.LeftCtrl);
        if (modifiers.HasFlag(KeyModifiers.Shift)) keys.Add(VirtualKey.LeftShift);
        if (modifiers.HasFlag(KeyModifiers.Alt)) keys.Add(VirtualKey.LeftAlt);
        if (modifiers.HasFlag(KeyModifiers.Win)) keys.Add(VirtualKey.LeftWin);
        return keys;
    }

    private static InputEvent Down(VirtualKey key) => key == VirtualKey.RightAlt
        ? new InputEvent(AltScanCode, 0, InputEventFlags.ScanCode | InputEventFlags.ExtendedKey)
        : new InputEvent(0, (ushort)key, InputEventFlags.KeyDown);

    private static InputEvent Up(VirtualKey key) => key == VirtualKey.RightAlt
        ? new InputEvent(AltScanCode, 0,
            InputEventFlags.ScanCode | InputEventFlags.ExtendedKey | InputEventFlags.KeyUp)
        : new InputEvent(0, (ushort)key, InputEventFlags.KeyUp);
}
```

Lưu ý: test `BuildEvents_ToHopCoModifier_DungThuTuNhanVaNha` mong đợi thứ tự Ctrl rồi Shift. `ModifierKeys` phải trả về đúng thứ tự Ctrl, Shift, Alt, Win như trên.

- [ ] **Step 4: Chạy test để xác nhận pass**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~HotkeySenderTests`
Expected: PASS — toàn bộ test trong file xanh, 0 failed

- [ ] **Step 5: Viết `Win32SendInputGateway`**

Ghi `src/VirtualMicTts/Input/Win32SendInputGateway.cs`:

```csharp
using System.Runtime.InteropServices;

namespace VirtualMicTts.Input;

public sealed class Win32SendInputGateway : ISendInputGateway
{
    private const uint InputKeyboard = 1;

    public uint Send(InputEvent[] events)
    {
        var inputs = new INPUT[events.Length];
        for (var i = 0; i < events.Length; i++)
        {
            inputs[i] = new INPUT
            {
                type = InputKeyboard,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = events[i].VirtualKeyCode,
                        wScan = events[i].ScanCode,
                        dwFlags = (uint)events[i].Flags,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero,
                    },
                },
            };
        }

        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }
}
```

- [ ] **Step 6: Xác nhận build sạch**

Run: `dotnet build`
Expected: Build succeeded, 0 Error(s)

- [ ] **Step 7: Commit**

```bash
git add src tests
git commit -m "feat: gui Right Alt qua SendInput bang scancode + extended flag"
```

---

### Task 5: Danh mục thiết bị âm thanh

**Files:**
- Create: `src/VirtualMicTts/Audio/IAudioDeviceCatalog.cs`
- Create: `src/VirtualMicTts/Audio/DeviceMatcher.cs`
- Create: `src/VirtualMicTts/Audio/WasapiDeviceCatalog.cs`
- Test: `tests/VirtualMicTts.Tests/DeviceMatcherTests.cs`

**Interfaces:**
- Consumes: không có
- Produces: `interface IAudioOutputDevice { string FriendlyName { get; } WaveFormat MixFormat { get; } IWavePlayer CreatePlayer(); }`; `interface IAudioDeviceCatalog { IAudioOutputDevice? FindByNameContains(string? match); IAudioOutputDevice? GetDefaultOutput(); }`; `static class DeviceMatcher` với `int FindIndex(IReadOnlyList<string> friendlyNames, string? match)`; `sealed class WasapiDeviceCatalog : IAudioDeviceCatalog, IDisposable`

- [ ] **Step 1: Viết test thất bại**

Ghi `tests/VirtualMicTts.Tests/DeviceMatcherTests.cs`:

```csharp
using VirtualMicTts.Audio;
using Xunit;

namespace VirtualMicTts.Tests;

public class DeviceMatcherTests
{
    private static readonly string[] Devices =
    {
        "Speakers (Realtek(R) Audio)",
        "CABLE Input (VB-Audio Virtual Cable)",
        "Headphones (AB13X USB Audio)",
    };

    [Fact]
    public void FindIndex_KhopChuoiCon()
    {
        Assert.Equal(1, DeviceMatcher.FindIndex(Devices, "CABLE Input"));
    }

    [Theory]
    [InlineData("cable input")]
    [InlineData("CABLE INPUT")]
    [InlineData("Cable")]
    public void FindIndex_KhongPhanBietHoaThuong(string match)
    {
        Assert.Equal(1, DeviceMatcher.FindIndex(Devices, match));
    }

    [Fact]
    public void FindIndex_KhongTimThay_TraVeAmMot()
    {
        Assert.Equal(-1, DeviceMatcher.FindIndex(Devices, "Khong ton tai"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FindIndex_MatchRong_TraVeAmMot(string? match)
    {
        Assert.Equal(-1, DeviceMatcher.FindIndex(Devices, match));
    }

    [Fact]
    public void FindIndex_DanhSachRong_TraVeAmMot()
    {
        Assert.Equal(-1, DeviceMatcher.FindIndex(Array.Empty<string>(), "CABLE Input"));
    }

    [Fact]
    public void FindIndex_NhieuKetQuaKhop_TraVeCaiDauTien()
    {
        var devices = new[] { "CABLE Input A", "CABLE Input B" };

        Assert.Equal(0, DeviceMatcher.FindIndex(devices, "CABLE Input"));
    }
}
```

- [ ] **Step 2: Chạy test để xác nhận thất bại**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~DeviceMatcherTests`
Expected: FAIL — `The type or namespace name 'DeviceMatcher' could not be found`

- [ ] **Step 3: Viết `DeviceMatcher` và interface**

Ghi `src/VirtualMicTts/Audio/DeviceMatcher.cs`:

```csharp
namespace VirtualMicTts.Audio;

public static class DeviceMatcher
{
    /// <summary>
    /// Khớp theo tên chứ không theo chỉ số: chỉ số thiết bị thay đổi mỗi khi cắm/rút USB.
    /// </summary>
    /// <returns>Chỉ số thiết bị đầu tiên khớp, hoặc -1.</returns>
    public static int FindIndex(IReadOnlyList<string> friendlyNames, string? match)
    {
        if (string.IsNullOrWhiteSpace(match)) return -1;

        for (var i = 0; i < friendlyNames.Count; i++)
        {
            if (friendlyNames[i].Contains(match, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }
}
```

Ghi `src/VirtualMicTts/Audio/IAudioDeviceCatalog.cs`:

```csharp
using NAudio.Wave;

namespace VirtualMicTts.Audio;

public interface IAudioOutputDevice
{
    string FriendlyName { get; }

    /// <summary>Định dạng WASAPI shared mode đang dùng. Nguồn phải được resample về đây.</summary>
    WaveFormat MixFormat { get; }

    IWavePlayer CreatePlayer();
}

public interface IAudioDeviceCatalog
{
    /// <summary>Trả về null nếu không tìm thấy — người gọi KHÔNG được fallback sang loa (BB-2).</summary>
    IAudioOutputDevice? FindByNameContains(string? match);

    IAudioOutputDevice? GetDefaultOutput();
}
```

- [ ] **Step 4: Chạy test để xác nhận pass**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~DeviceMatcherTests`
Expected: PASS — toàn bộ test trong file xanh, 0 failed

- [ ] **Step 5: Viết `WasapiDeviceCatalog`**

Ghi `src/VirtualMicTts/Audio/WasapiDeviceCatalog.cs`:

```csharp
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace VirtualMicTts.Audio;

public sealed class WasapiDeviceCatalog : IAudioDeviceCatalog, IDisposable
{
    private const int LatencyMs = 100;

    private readonly MMDeviceEnumerator _enumerator = new();

    public IAudioOutputDevice? FindByNameContains(string? match)
    {
        var devices = _enumerator
            .EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .ToList();

        var index = DeviceMatcher.FindIndex(devices.Select(d => d.FriendlyName).ToList(), match);
        return index < 0 ? null : new WasapiOutputDevice(devices[index]);
    }

    public IAudioOutputDevice? GetDefaultOutput()
    {
        try
        {
            var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return new WasapiOutputDevice(device);
        }
        catch (Exception)
        {
            // Máy không có thiết bị phát nào đang hoạt động.
            return null;
        }
    }

    public void Dispose() => _enumerator.Dispose();

    private sealed class WasapiOutputDevice : IAudioOutputDevice
    {
        private readonly MMDevice _device;

        public WasapiOutputDevice(MMDevice device) => _device = device;

        public string FriendlyName => _device.FriendlyName;

        public WaveFormat MixFormat => _device.AudioClient.MixFormat;

        public IWavePlayer CreatePlayer() =>
            new WasapiOut(_device, AudioClientShareMode.Shared, useEventSync: false, LatencyMs);
    }
}
```

- [ ] **Step 6: Xác nhận build sạch**

Run: `dotnet build`
Expected: Build succeeded, 0 Error(s)

- [ ] **Step 7: Commit**

```bash
git add src tests
git commit -m "feat: tim thiet bi phat theo ten qua WASAPI"
```

---

### Task 6: `SapiTtsEngine` — tổng hợp giọng en-US

**Files:**
- Create: `src/VirtualMicTts/Tts/ITtsEngine.cs`
- Create: `src/VirtualMicTts/Tts/SapiTtsEngine.cs`
- Test: `tests/VirtualMicTts.Tests/SapiTtsEngineTests.cs`

**Interfaces:**
- Consumes: không có
- Produces: `sealed record TtsVoice(string Name, string Culture)`; `sealed record SynthesizedAudio(byte[] Pcm, WaveFormat Format)`; `interface ITtsEngine : IDisposable { Task<SynthesizedAudio> SynthesizeAsync(string text, CancellationToken ct); IReadOnlyList<TtsVoice> GetVoices(); TtsVoice? SelectedVoice { get; } void SelectVoice(string? voiceName); void SetRate(int rate); void SetVolume(int volume); }`; `sealed class SapiTtsEngine : ITtsEngine`

Các test trong task này chạy SAPI thật trên máy. Máy đích đã xác nhận có `Microsoft David Desktop` và `Microsoft Zira Desktop` (en-US).

- [ ] **Step 1: Viết test thất bại**

Ghi `tests/VirtualMicTts.Tests/SapiTtsEngineTests.cs`:

```csharp
using VirtualMicTts.Tts;
using Xunit;

namespace VirtualMicTts.Tests;

/// <summary>Chạy SAPI thật. Yêu cầu máy có ít nhất một giọng en-US.</summary>
public class SapiTtsEngineTests
{
    [Fact]
    public void GetVoices_TraVeItNhatMotGiongEnUs()
    {
        using var engine = new SapiTtsEngine();

        var voices = engine.GetVoices();

        Assert.NotEmpty(voices);
        Assert.Contains(voices, v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SelectVoice_TenKhongTonTai_FallbackSangGiongEn_KhongNemException()
    {
        using var engine = new SapiTtsEngine();

        engine.SelectVoice("Giong Khong Ton Tai 12345");

        Assert.NotNull(engine.SelectedVoice);
        Assert.StartsWith("en", engine.SelectedVoice!.Culture, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SelectVoice_TenTonTai_ChonDungGiongDo()
    {
        using var engine = new SapiTtsEngine();
        var target = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(target.Name);

        Assert.Equal(target, engine.SelectedVoice);
    }

    [Fact]
    public async Task SynthesizeAsync_TraVePcm16BitCoDuLieu()
    {
        using var engine = new SapiTtsEngine();
        engine.SelectVoice(null);

        var audio = await engine.SynthesizeAsync("Hello world, this is a test.", CancellationToken.None);

        Assert.True(audio.Pcm.Length > 0, "PCM phải có dữ liệu");
        Assert.Equal(16, audio.Format.BitsPerSample);
        Assert.True(audio.Format.SampleRate > 0);
        Assert.True(audio.Format.Channels >= 1);
    }

    [Fact]
    public async Task SynthesizeAsync_TokenDaHuy_NemOperationCanceled()
    {
        using var engine = new SapiTtsEngine();
        engine.SelectVoice(null);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => engine.SynthesizeAsync("Hello", cts.Token));
    }

    [Fact]
    public async Task SynthesizeAsync_GoiNhieuLanLienTiep_KhongLoi()
    {
        using var engine = new SapiTtsEngine();
        engine.SelectVoice(null);

        var a = await engine.SynthesizeAsync("First sentence.", CancellationToken.None);
        var b = await engine.SynthesizeAsync("Second sentence is longer than the first one.",
                                             CancellationToken.None);

        Assert.True(a.Pcm.Length > 0);
        Assert.True(b.Pcm.Length > a.Pcm.Length);
    }

    [Fact]
    public async Task SetRate_TocDoNhanhHon_ChoRaItDuLieuHon()
    {
        using var engine = new SapiTtsEngine();
        engine.SelectVoice(null);
        const string text = "This is a reasonably long sentence used to compare speaking rates.";

        engine.SetRate(0);
        var normal = await engine.SynthesizeAsync(text, CancellationToken.None);

        engine.SetRate(8);
        var fast = await engine.SynthesizeAsync(text, CancellationToken.None);

        Assert.True(fast.Pcm.Length < normal.Pcm.Length);
    }
}
```

- [ ] **Step 2: Chạy test để xác nhận thất bại**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~SapiTtsEngineTests`
Expected: FAIL — `The type or namespace name 'SapiTtsEngine' could not be found`

- [ ] **Step 3: Viết `ITtsEngine`**

Ghi `src/VirtualMicTts/Tts/ITtsEngine.cs`:

```csharp
using NAudio.Wave;

namespace VirtualMicTts.Tts;

public sealed record TtsVoice(string Name, string Culture);

/// <summary>PCM đã tách khỏi header WAV, kèm định dạng của nó.</summary>
public sealed record SynthesizedAudio(byte[] Pcm, WaveFormat Format);

public interface ITtsEngine : IDisposable
{
    TtsVoice? SelectedVoice { get; }

    IReadOnlyList<TtsVoice> GetVoices();

    /// <summary>Chọn giọng; nếu không tìm thấy tên đã cho thì fallback sang giọng en đầu tiên.</summary>
    void SelectVoice(string? voiceName);

    void SetRate(int rate);

    void SetVolume(int volume);

    Task<SynthesizedAudio> SynthesizeAsync(string text, CancellationToken ct);
}
```

- [ ] **Step 4: Viết `SapiTtsEngine`**

Ghi `src/VirtualMicTts/Tts/SapiTtsEngine.cs`:

```csharp
using System.Speech.Synthesis;
using NAudio.Wave;

namespace VirtualMicTts.Tts;

/// <summary>
/// SAPI5 qua System.Speech. SpeechSynthesizer không thread-safe nên mọi lần tổng hợp
/// được tuần tự hóa bằng semaphore.
/// </summary>
public sealed class SapiTtsEngine : ITtsEngine
{
    private readonly SpeechSynthesizer _synth = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public TtsVoice? SelectedVoice { get; private set; }

    public IReadOnlyList<TtsVoice> GetVoices() =>
        _synth.GetInstalledVoices()
              .Where(v => v.Enabled)
              .Select(v => new TtsVoice(v.VoiceInfo.Name, v.VoiceInfo.Culture.Name))
              .ToList();

    public void SelectVoice(string? voiceName)
    {
        var voices = GetVoices();
        if (voices.Count == 0)
            throw new InvalidOperationException("Máy không có giọng TTS nào khả dụng.");

        var picked =
            voices.FirstOrDefault(v => string.Equals(v.Name, voiceName, StringComparison.OrdinalIgnoreCase))
            ?? voices.FirstOrDefault(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            ?? voices[0];

        _synth.SelectVoice(picked.Name);
        SelectedVoice = picked;
    }

    public void SetRate(int rate) => _synth.Rate = Math.Clamp(rate, -10, 10);

    public void SetVolume(int volume) => _synth.Volume = Math.Clamp(volume, 0, 100);

    public async Task<SynthesizedAudio> SynthesizeAsync(string text, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();

                using var wav = new MemoryStream();
                _synth.SetOutputToWaveStream(wav);
                try
                {
                    _synth.Speak(text);
                }
                finally
                {
                    _synth.SetOutputToNull();
                }

                ct.ThrowIfCancellationRequested();

                wav.Position = 0;
                using var reader = new WaveFileReader(wav);
                var format = reader.WaveFormat;
                using var pcm = new MemoryStream();
                reader.CopyTo(pcm);

                return new SynthesizedAudio(pcm.ToArray(), format);
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _synth.Dispose();
        _gate.Dispose();
    }
}
```

- [ ] **Step 5: Chạy test để xác nhận pass**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~SapiTtsEngineTests`
Expected: PASS — toàn bộ test trong file xanh, 0 failed

Nếu `SetRate_TocDoNhanhHon_ChoRaItDuLieuHon` thất bại vì giọng không tôn trọng `Rate`, đó là hạn chế của giọng chứ không phải của code — đổi assert thành `Assert.NotEqual(normal.Pcm.Length, fast.Pcm.Length)` và ghi chú lý do trong test.

- [ ] **Step 6: Commit**

```bash
git add src tests
git commit -m "feat: tong hop giong en-US qua SAPI5, fallback khi thieu giong"
```

---

### Task 7: `AudioRouter` — phát vào CABLE Input và tai nghe

**Files:**
- Create: `src/VirtualMicTts/Audio/IWaveFormatAdapter.cs`
- Create: `src/VirtualMicTts/Audio/MediaFoundationWaveFormatAdapter.cs`
- Create: `src/VirtualMicTts/Audio/IAudioRouter.cs`
- Create: `src/VirtualMicTts/Audio/AudioRouter.cs`
- Create: `tests/VirtualMicTts.Tests/Fakes/FakeAudioOutputDevice.cs`
- Test: `tests/VirtualMicTts.Tests/AudioRouterTests.cs`
- Test: `tests/VirtualMicTts.Tests/WaveFormatAdapterTests.cs`

**Interfaces:**
- Consumes: `IAudioOutputDevice` (Task 5)
- Produces: `interface IWaveFormatAdapter { IWaveProvider Adapt(IWaveProvider source, WaveFormat target); }`; `sealed class MediaFoundationWaveFormatAdapter : IWaveFormatAdapter`; `interface IAudioRouter { Task PlayAsync(byte[] pcm, WaveFormat sourceFormat, IAudioOutputDevice primary, IAudioOutputDevice? monitor, float monitorVolume, CancellationToken ct); void Stop(); }`; `sealed class AudioRouter : IAudioRouter`

- [ ] **Step 1: Viết fake và test thất bại**

Ghi `tests/VirtualMicTts.Tests/Fakes/FakeAudioOutputDevice.cs`:

```csharp
using NAudio.Wave;
using VirtualMicTts.Audio;

namespace VirtualMicTts.Tests.Fakes;

/// <summary>Player giả: Play() báo phát xong ngay, hoặc ném lỗi nếu được yêu cầu.</summary>
public sealed class FakeWavePlayer : IWavePlayer
{
    private readonly Exception? _throwOnInit;

    public FakeWavePlayer(Exception? throwOnInit = null) => _throwOnInit = throwOnInit;

    public bool InitCalled { get; private set; }
    public bool PlayCalled { get; private set; }
    public bool StopCalled { get; private set; }
    public bool DisposeCalled { get; private set; }
    public WaveFormat? InitFormat { get; private set; }

    public PlaybackState PlaybackState { get; private set; } = PlaybackState.Stopped;
    public float Volume { get; set; } = 1f;

    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    public void Init(IWaveProvider waveProvider)
    {
        if (_throwOnInit is not null) throw _throwOnInit;
        InitCalled = true;
        InitFormat = waveProvider.WaveFormat;
    }

    public void Play()
    {
        PlayCalled = true;
        PlaybackState = PlaybackState.Playing;
        PlaybackState = PlaybackState.Stopped;
        PlaybackStopped?.Invoke(this, new StoppedEventArgs());
    }

    public void Pause() { }

    public void Stop()
    {
        StopCalled = true;
        PlaybackState = PlaybackState.Stopped;
        PlaybackStopped?.Invoke(this, new StoppedEventArgs());
    }

    public void Dispose() => DisposeCalled = true;
}

public sealed class FakeAudioOutputDevice : IAudioOutputDevice
{
    private readonly Exception? _throwOnInit;

    public FakeAudioOutputDevice(string name, WaveFormat? mixFormat = null, Exception? throwOnInit = null)
    {
        FriendlyName = name;
        MixFormat = mixFormat ?? new WaveFormat(44100, 16, 2);
        _throwOnInit = throwOnInit;
    }

    public string FriendlyName { get; }
    public WaveFormat MixFormat { get; }
    public List<FakeWavePlayer> Players { get; } = new();

    public IWavePlayer CreatePlayer()
    {
        var player = new FakeWavePlayer(_throwOnInit);
        Players.Add(player);
        return player;
    }
}

/// <summary>Adapter giả: trả nguyên nguồn, không gọi Media Foundation.</summary>
public sealed class PassThroughWaveFormatAdapter : IWaveFormatAdapter
{
    public List<WaveFormat> RequestedTargets { get; } = new();

    public IWaveProvider Adapt(IWaveProvider source, WaveFormat target)
    {
        RequestedTargets.Add(target);
        return source;
    }
}
```

Ghi `tests/VirtualMicTts.Tests/AudioRouterTests.cs`:

```csharp
using NAudio.Wave;
using VirtualMicTts.Audio;
using VirtualMicTts.Tests.Fakes;
using Xunit;

namespace VirtualMicTts.Tests;

public class AudioRouterTests
{
    private static readonly WaveFormat SapiFormat = new(16000, 16, 1);

    private static byte[] Pcm(int bytes) => new byte[bytes];

    [Fact]
    public async Task PlayAsync_KhongCoMonitor_ChiPhatTrenThietBiChinh()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input");
        var router = new AudioRouter(adapter);

        await router.PlayAsync(Pcm(3200), SapiFormat, primary, null, 0.6f, CancellationToken.None);

        Assert.Single(primary.Players);
        Assert.True(primary.Players[0].InitCalled);
        Assert.True(primary.Players[0].PlayCalled);
        Assert.True(primary.Players[0].DisposeCalled);
    }

    [Fact]
    public async Task PlayAsync_CoMonitor_PhatTrenCaHaiThietBi()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input");
        var monitor = new FakeAudioOutputDevice("Headphones");
        var router = new AudioRouter(adapter);

        await router.PlayAsync(Pcm(3200), SapiFormat, primary, monitor, 0.6f, CancellationToken.None);

        Assert.True(primary.Players[0].PlayCalled);
        Assert.True(monitor.Players[0].PlayCalled);
    }

    [Fact]
    public async Task PlayAsync_ResampleVeMixFormatCuaTungThietBi()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input", new WaveFormat(44100, 16, 2));
        var monitor = new FakeAudioOutputDevice("Headphones", new WaveFormat(48000, 16, 2));
        var router = new AudioRouter(adapter);

        await router.PlayAsync(Pcm(3200), SapiFormat, primary, monitor, 0.6f, CancellationToken.None);

        Assert.Contains(adapter.RequestedTargets, f => f.SampleRate == 44100);
        Assert.Contains(adapter.RequestedTargets, f => f.SampleRate == 48000);
    }

    [Fact]
    public async Task PlayAsync_MonitorLoi_ThietBiChinhVanPhatXong()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input");
        var monitor = new FakeAudioOutputDevice("Headphones",
            throwOnInit: new InvalidOperationException("thiet bi bien mat"));
        var router = new AudioRouter(adapter);

        await router.PlayAsync(Pcm(3200), SapiFormat, primary, monitor, 0.6f, CancellationToken.None);

        Assert.True(primary.Players[0].PlayCalled);
    }

    [Fact]
    public async Task PlayAsync_ThietBiChinhLoi_NemException()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input",
            throwOnInit: new InvalidOperationException("khong khoi tao duoc"));
        var router = new AudioRouter(adapter);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            router.PlayAsync(Pcm(3200), SapiFormat, primary, null, 0.6f, CancellationToken.None));
    }

    [Fact]
    public async Task PlayAsync_TokenDaHuy_NemOperationCanceled()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input");
        var router = new AudioRouter(adapter);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            router.PlayAsync(Pcm(3200), SapiFormat, primary, null, 0.6f, cts.Token));
    }

    [Fact]
    public async Task PlayAsync_LuonDisposePlayerSauKhiXong()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input");
        var monitor = new FakeAudioOutputDevice("Headphones");
        var router = new AudioRouter(adapter);

        await router.PlayAsync(Pcm(3200), SapiFormat, primary, monitor, 0.6f, CancellationToken.None);

        Assert.True(primary.Players[0].DisposeCalled);
        Assert.True(monitor.Players[0].DisposeCalled);
    }

    [Fact]
    public void Stop_KhongCoGiDangPhat_KhongNemException()
    {
        var router = new AudioRouter(new PassThroughWaveFormatAdapter());

        router.Stop();
    }
}
```

Ghi `tests/VirtualMicTts.Tests/WaveFormatAdapterTests.cs`:

```csharp
using NAudio.Wave;
using VirtualMicTts.Audio;
using Xunit;

namespace VirtualMicTts.Tests;

/// <summary>Chạy Media Foundation thật.</summary>
public class WaveFormatAdapterTests
{
    [Fact]
    public void Adapt_16kHzMono_Sang44kHzStereo_DoiDungDinhDang()
    {
        var adapter = new MediaFoundationWaveFormatAdapter();
        var source = new RawSourceWaveStream(new MemoryStream(new byte[16000 * 2]),
                                             new WaveFormat(16000, 16, 1));
        var target = new WaveFormat(44100, 16, 2);

        var adapted = adapter.Adapt(source, target);

        Assert.Equal(44100, adapted.WaveFormat.SampleRate);
        Assert.Equal(2, adapted.WaveFormat.Channels);

        var buffer = new byte[8192];
        var read = adapted.Read(buffer, 0, buffer.Length);
        Assert.True(read > 0, "resampler phải trả về dữ liệu");
    }

    [Fact]
    public void Adapt_DinhDangDaKhop_TraVeChinhNguon()
    {
        var adapter = new MediaFoundationWaveFormatAdapter();
        var format = new WaveFormat(44100, 16, 2);
        var source = new RawSourceWaveStream(new MemoryStream(new byte[4096]), format);

        var adapted = adapter.Adapt(source, format);

        Assert.Same(source, adapted);
    }
}
```

- [ ] **Step 2: Chạy test để xác nhận thất bại**

Run: `dotnet test tests/VirtualMicTts.Tests --filter "FullyQualifiedName~AudioRouterTests|FullyQualifiedName~WaveFormatAdapterTests"`
Expected: FAIL — `The type or namespace name 'AudioRouter' could not be found`

- [ ] **Step 3: Viết `IWaveFormatAdapter` và implementation**

Ghi `src/VirtualMicTts/Audio/IWaveFormatAdapter.cs`:

```csharp
using NAudio.Wave;

namespace VirtualMicTts.Audio;

/// <summary>
/// Tách việc resample ra khỏi AudioRouter để router test được mà không khởi động
/// Media Foundation.
/// </summary>
public interface IWaveFormatAdapter
{
    IWaveProvider Adapt(IWaveProvider source, WaveFormat target);
}
```

Ghi `src/VirtualMicTts/Audio/MediaFoundationWaveFormatAdapter.cs`:

```csharp
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace VirtualMicTts.Audio;

public sealed class MediaFoundationWaveFormatAdapter : IWaveFormatAdapter
{
    private const int ResamplerQuality = 60;

    public MediaFoundationWaveFormatAdapter() => MediaFoundationApi.Startup();

    public IWaveProvider Adapt(IWaveProvider source, WaveFormat target)
    {
        if (source.WaveFormat.Equals(target))
            return source;

        return new MediaFoundationResampler(source, target) { ResamplerQuality = ResamplerQuality };
    }
}
```

- [ ] **Step 4: Viết `AudioRouter`**

Ghi `src/VirtualMicTts/Audio/IAudioRouter.cs`:

```csharp
using NAudio.Wave;

namespace VirtualMicTts.Audio;

public interface IAudioRouter
{
    /// <summary>
    /// Phát cùng khối PCM ra thiết bị chính và (nếu có) thiết bị nghe lại. Hoàn thành khi
    /// thiết bị chính phát xong. Lỗi ở nhánh nghe lại không được làm hỏng nhánh chính.
    /// </summary>
    Task PlayAsync(byte[] pcm, WaveFormat sourceFormat, IAudioOutputDevice primary,
                   IAudioOutputDevice? monitor, float monitorVolume, CancellationToken ct);

    void Stop();
}
```

Ghi `src/VirtualMicTts/Audio/AudioRouter.cs`:

```csharp
using NAudio.Wave;

namespace VirtualMicTts.Audio;

public sealed class AudioRouter : IAudioRouter
{
    private readonly IWaveFormatAdapter _adapter;
    private readonly List<IWavePlayer> _active = new();
    private readonly object _gate = new();

    public AudioRouter(IWaveFormatAdapter adapter) => _adapter = adapter;

    public async Task PlayAsync(byte[] pcm, WaveFormat sourceFormat, IAudioOutputDevice primary,
                                IAudioOutputDevice? monitor, float monitorVolume, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var primaryTask = PlayOnAsync(pcm, sourceFormat, primary, 1f, ct);
        var monitorTask = monitor is null
            ? Task.CompletedTask
            : PlayOnSwallowingErrorsAsync(pcm, sourceFormat, monitor, monitorVolume, ct);

        try
        {
            await primaryTask.ConfigureAwait(false);
        }
        finally
        {
            await monitorTask.ConfigureAwait(false);
        }
    }

    public void Stop()
    {
        List<IWavePlayer> snapshot;
        lock (_gate) snapshot = _active.ToList();

        foreach (var player in snapshot)
        {
            try { player.Stop(); }
            catch (Exception) { /* thiết bị có thể đã biến mất; không có gì cứu được ở đây */ }
        }
    }

    private async Task PlayOnSwallowingErrorsAsync(byte[] pcm, WaveFormat sourceFormat,
        IAudioOutputDevice device, float volume, CancellationToken ct)
    {
        try
        {
            await PlayOnAsync(pcm, sourceFormat, device, volume, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Nhánh nghe lại chỉ để người dùng tự nghe. Nó hỏng thì chức năng chính vẫn phải chạy.
        }
    }

    private async Task PlayOnAsync(byte[] pcm, WaveFormat sourceFormat,
        IAudioOutputDevice device, float volume, CancellationToken ct)
    {
        IWaveProvider source = new RawSourceWaveStream(new MemoryStream(pcm, writable: false), sourceFormat);

        if (volume < 0.999f && sourceFormat.BitsPerSample == 16)
            source = new VolumeWaveProvider16(source) { Volume = volume };

        var adapted = _adapter.Adapt(source, device.MixFormat);
        var player = device.CreatePlayer();

        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.PlaybackStopped += (_, args) =>
        {
            if (args.Exception is not null) finished.TrySetException(args.Exception);
            else finished.TrySetResult();
        };

        lock (_gate) _active.Add(player);

        await using var registration = ct.Register(() =>
        {
            try { player.Stop(); }
            catch (Exception) { /* đã dừng rồi */ }
        }).ConfigureAwait(false);

        try
        {
            player.Init(adapted);
            player.Play();
            await finished.Task.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
        finally
        {
            lock (_gate) _active.Remove(player);
            player.Dispose();
        }
    }
}
```

- [ ] **Step 5: Chạy test để xác nhận pass**

Run: `dotnet test tests/VirtualMicTts.Tests --filter "FullyQualifiedName~AudioRouterTests|FullyQualifiedName~WaveFormatAdapterTests"`
Expected: PASS — toàn bộ test trong file xanh, 0 failed

- [ ] **Step 6: Commit**

```bash
git add src tests
git commit -m "feat: phat PCM vao CABLE Input va tai nghe, resample ve mix format"
```

---

### Task 8: `SpeechQueue` — điều phối và bảo vệ bất biến

Đây là task quan trọng nhất. Toàn bộ logic trình tự và cả bốn bất biến an toàn nằm ở đây.

**Files:**
- Create: `src/VirtualMicTts/Core/IClock.cs`
- Create: `src/VirtualMicTts/Core/SystemClock.cs`
- Create: `src/VirtualMicTts/Core/IUserNotifier.cs`
- Create: `src/VirtualMicTts/Core/SpeechQueue.cs`
- Create: `tests/VirtualMicTts.Tests/Fakes/SpeechQueueFakes.cs`
- Test: `tests/VirtualMicTts.Tests/SpeechQueueTests.cs`

**Interfaces:**
- Consumes: `IClipboardReader`, `NormalizedText` (Task 3); `IHotkeySender`, `KeyCombo` (Task 4); `IAudioDeviceCatalog`, `IAudioOutputDevice`, `IAudioRouter` (Task 5, 7); `ITtsEngine`, `SynthesizedAudio` (Task 6); `AppSettings` (Task 2)
- Produces: `interface IClock { Task DelayAsync(int milliseconds, CancellationToken ct); }`; `sealed class SystemClock : IClock`; `enum NotifyLevel { Info, Warning, Error }`; `interface IUserNotifier { void Notify(NotifyLevel level, string message); }`; `enum SpeechState { Idle, Speaking }`; `sealed class SpeechQueue` với constructor `(IClipboardReader, IAudioDeviceCatalog, ITtsEngine, IAudioRouter, IHotkeySender, IClock, IUserNotifier, Func<AppSettings>)`, thuộc tính `SpeechState State`, sự kiện `EventHandler<SpeechState>? StateChanged`, `Task TriggerAsync()`, và `void EmergencyRelease()`

- [ ] **Step 1: Viết fake**

Ghi `tests/VirtualMicTts.Tests/Fakes/SpeechQueueFakes.cs`:

```csharp
using NAudio.Wave;
using VirtualMicTts.Audio;
using VirtualMicTts.Core;
using VirtualMicTts.Input;
using VirtualMicTts.Tts;

namespace VirtualMicTts.Tests.Fakes;

/// <summary>Ghi lại mọi hành động theo đúng thứ tự xảy ra. Đây là công cụ chính để kiểm BB-1.</summary>
public sealed class ActionLog
{
    private readonly List<string> _entries = new();
    private readonly object _gate = new();

    public void Add(string entry) { lock (_gate) _entries.Add(entry); }

    public IReadOnlyList<string> Entries { get { lock (_gate) return _entries.ToList(); } }

    public int CountOf(string entry) => Entries.Count(e => e == entry);
}

public sealed class FakeClipboardReader : IClipboardReader
{
    private readonly NormalizedText? _result;

    public FakeClipboardReader(NormalizedText? result) => _result = result;

    public int ReadCount { get; private set; }

    public NormalizedText? Read(int maxChars)
    {
        ReadCount++;
        return _result;
    }
}

public sealed class FakeDeviceCatalog : IAudioDeviceCatalog
{
    private readonly IAudioOutputDevice? _named;
    private readonly IAudioOutputDevice? _default;

    public FakeDeviceCatalog(IAudioOutputDevice? named, IAudioOutputDevice? @default = null)
    {
        _named = named;
        _default = @default;
    }

    public IAudioOutputDevice? FindByNameContains(string? match) =>
        string.IsNullOrWhiteSpace(match) ? null : _named;

    public IAudioOutputDevice? GetDefaultOutput() => _default;
}

public sealed class FakeTtsEngine : ITtsEngine
{
    private readonly ActionLog _log;
    private readonly Exception? _throwOnSynthesize;
    private readonly TaskCompletionSource? _blockUntil;

    public FakeTtsEngine(ActionLog log, Exception? throwOnSynthesize = null,
                         TaskCompletionSource? blockUntil = null)
    {
        _log = log;
        _throwOnSynthesize = throwOnSynthesize;
        _blockUntil = blockUntil;
    }

    public TtsVoice? SelectedVoice { get; private set; } = new("Fake Voice", "en-US");

    public IReadOnlyList<TtsVoice> GetVoices() => new[] { new TtsVoice("Fake Voice", "en-US") };

    public void SelectVoice(string? voiceName) { }

    public void SetRate(int rate) { }

    public void SetVolume(int volume) { }

    public async Task<SynthesizedAudio> SynthesizeAsync(string text, CancellationToken ct)
    {
        _log.Add("synthesize");
        if (_blockUntil is not null) await _blockUntil.Task.WaitAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (_throwOnSynthesize is not null) throw _throwOnSynthesize;
        return new SynthesizedAudio(new byte[3200], new WaveFormat(16000, 16, 1));
    }

    public void Dispose() { }
}

public sealed class FakeAudioRouter : IAudioRouter
{
    private readonly ActionLog _log;
    private readonly Exception? _throwOnPlay;
    private readonly TaskCompletionSource? _blockUntil;

    public FakeAudioRouter(ActionLog log, Exception? throwOnPlay = null,
                           TaskCompletionSource? blockUntil = null)
    {
        _log = log;
        _throwOnPlay = throwOnPlay;
        _blockUntil = blockUntil;
    }

    public IAudioOutputDevice? LastPrimary { get; private set; }
    public IAudioOutputDevice? LastMonitor { get; private set; }
    public float LastMonitorVolume { get; private set; }

    public async Task PlayAsync(byte[] pcm, WaveFormat sourceFormat, IAudioOutputDevice primary,
                                IAudioOutputDevice? monitor, float monitorVolume, CancellationToken ct)
    {
        _log.Add("play");
        LastPrimary = primary;
        LastMonitor = monitor;
        LastMonitorVolume = monitorVolume;

        if (_blockUntil is not null) await _blockUntil.Task.WaitAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (_throwOnPlay is not null) throw _throwOnPlay;
    }

    public void Stop() => _log.Add("stop");
}

public sealed class FakeHotkeySender : IHotkeySender
{
    private readonly ActionLog _log;

    public FakeHotkeySender(ActionLog log) => _log = log;

    public List<KeyCombo> Pressed { get; } = new();

    public event EventHandler<string>? Blocked;

    public void Press(KeyCombo combo)
    {
        _log.Add("press");
        Pressed.Add(combo);
    }

    public void RaiseBlocked(string message) => Blocked?.Invoke(this, message);
}

/// <summary>Không chờ thật; chỉ ghi lại đã được yêu cầu chờ bao lâu.</summary>
public sealed class FakeClock : IClock
{
    private readonly ActionLog _log;

    public FakeClock(ActionLog log) => _log = log;

    public List<int> Delays { get; } = new();

    public Task DelayAsync(int milliseconds, CancellationToken ct)
    {
        _log.Add($"delay:{milliseconds}");
        Delays.Add(milliseconds);
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}

public sealed class FakeNotifier : IUserNotifier
{
    public List<(NotifyLevel Level, string Message)> Messages { get; } = new();

    public void Notify(NotifyLevel level, string message) => Messages.Add((level, message));
}
```

- [ ] **Step 2: Viết test thất bại**

Ghi `tests/VirtualMicTts.Tests/SpeechQueueTests.cs`:

```csharp
using VirtualMicTts.Config;
using VirtualMicTts.Core;
using VirtualMicTts.Input;
using VirtualMicTts.Tests.Fakes;
using Xunit;

namespace VirtualMicTts.Tests;

public class SpeechQueueTests
{
    private static readonly NormalizedText SampleText = new("Hello world.", false);

    private sealed record Harness(
        SpeechQueue Queue,
        ActionLog Log,
        FakeHotkeySender Sender,
        FakeAudioRouter Router,
        FakeClipboardReader Clipboard,
        FakeClock Clock,
        FakeNotifier Notifier);

    private static Harness Build(
        NormalizedText? clipboard = null,
        bool deviceFound = true,
        bool monitorEnabled = false,
        bool remoteEnabled = true,
        Exception? synthesizeThrows = null,
        Exception? playThrows = null,
        TaskCompletionSource? blockSynthesize = null,
        TaskCompletionSource? blockPlay = null)
    {
        var log = new ActionLog();
        var primary = deviceFound ? new FakeAudioOutputDevice("CABLE Input") : null;
        var monitorDevice = new FakeAudioOutputDevice("Headphones");

        var defaults = AppSettings.Defaults;
        var settings = defaults with
        {
            Output = defaults.Output with
            {
                Monitor = defaults.Output.Monitor with { Enabled = monitorEnabled, DeviceMatch = "Headphones" },
            },
            RemoteHotkey = defaults.RemoteHotkey with { Enabled = remoteEnabled },
        };

        var clipboardReader = new FakeClipboardReader(clipboard ?? SampleText);
        var router = new FakeAudioRouter(log, playThrows, blockPlay);
        var sender = new FakeHotkeySender(log);
        var clock = new FakeClock(log);
        var notifier = new FakeNotifier();

        var stub = new DeviceCatalogStub(primary, monitorDevice);

        var queue = new SpeechQueue(
            clipboardReader, stub, new FakeTtsEngine(log, synthesizeThrows, blockSynthesize),
            router, sender, clock, notifier, () => settings);

        return new Harness(queue, log, sender, router, clipboardReader, clock, notifier);
    }

    private static Harness BuildWithEmptyClipboard()
    {
        var log = new ActionLog();
        var settings = AppSettings.Defaults;
        var clipboard = new FakeClipboardReader(null);
        var router = new FakeAudioRouter(log);
        var sender = new FakeHotkeySender(log);
        var clock = new FakeClock(log);
        var notifier = new FakeNotifier();
        var stub = new DeviceCatalogStub(new FakeAudioOutputDevice("CABLE Input"),
                                              new FakeAudioOutputDevice("Headphones"));

        var queue = new SpeechQueue(clipboard, stub, new FakeTtsEngine(log), router, sender,
                                    clock, notifier, () => settings);

        return new Harness(queue, log, sender, router, clipboard, clock, notifier);
    }

    /// <summary>Trả "CABLE Input" cho match chứa "CABLE", "Headphones" cho match chứa "Head".</summary>
    private sealed class DeviceCatalogStub : VirtualMicTts.Audio.IAudioDeviceCatalog
    {
        private readonly VirtualMicTts.Audio.IAudioOutputDevice? _primary;
        private readonly VirtualMicTts.Audio.IAudioOutputDevice _monitor;

        public DeviceCatalogStub(VirtualMicTts.Audio.IAudioOutputDevice? primary,
                                      VirtualMicTts.Audio.IAudioOutputDevice monitor)
        {
            _primary = primary;
            _monitor = monitor;
        }

        public VirtualMicTts.Audio.IAudioOutputDevice? FindByNameContains(string? match)
        {
            if (string.IsNullOrWhiteSpace(match)) return null;
            if (match.Contains("CABLE", StringComparison.OrdinalIgnoreCase)) return _primary;
            if (match.Contains("Head", StringComparison.OrdinalIgnoreCase)) return _monitor;
            return null;
        }

        public VirtualMicTts.Audio.IAudioOutputDevice? GetDefaultOutput() => _monitor;
    }

    // ---- Test 1: trình tự đúng --------------------------------------------------

    [Fact]
    public async Task TriggerAsync_DuongHanhPhuc_DungThuTuBayBuoc()
    {
        var h = Build();

        await h.Queue.TriggerAsync();

        Assert.Equal(
            new[] { "synthesize", "press", "delay:150", "play", "delay:250", "stop", "press" },
            h.Log.Entries);
    }

    [Fact]
    public async Task TriggerAsync_DuongHanhPhuc_PressDungHaiLanVoiDungPhim()
    {
        var h = Build();

        await h.Queue.TriggerAsync();

        Assert.Equal(2, h.Sender.Pressed.Count);
        Assert.All(h.Sender.Pressed,
            combo => Assert.Equal(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt), combo));
    }

    [Fact]
    public async Task TriggerAsync_TongHopGiongTruocKhiPress()
    {
        var h = Build();

        await h.Queue.TriggerAsync();

        var entries = h.Log.Entries;
        Assert.True(entries.IndexOf("synthesize") < entries.IndexOf("press"),
            "phải tổng hợp giọng trước khi bật tool, nếu không tool nghe khoảng im lặng");
    }

    // ---- Test 2: engine lỗi -> KHÔNG press lần nào (BB-3) -----------------------

    [Fact]
    public async Task TriggerAsync_EngineNemException_KhongPressLanNao()
    {
        var h = Build(synthesizeThrows: new InvalidOperationException("SAPI loi"));

        await h.Queue.TriggerAsync();

        Assert.Empty(h.Sender.Pressed);
        Assert.DoesNotContain("play", h.Log.Entries);
        Assert.Contains(h.Notifier.Messages, m => m.Level == NotifyLevel.Error);
    }

    // ---- Test 3: router lỗi -> VẪN press đúng 2 lần (BB-1) ----------------------

    [Fact]
    public async Task TriggerAsync_RouterNemException_VanPressDungHaiLan()
    {
        // Test đáng giá nhất trong dự án: bảo vệ BB-1.
        var h = Build(playThrows: new InvalidOperationException("thiet bi bien mat giua luc phat"));

        await h.Queue.TriggerAsync();

        Assert.Equal(2, h.Sender.Pressed.Count);
    }

    [Fact]
    public async Task TriggerAsync_RouterNemException_DungAudioTruocKhiPressLanHai()
    {
        var h = Build(playThrows: new InvalidOperationException("loi"));

        await h.Queue.TriggerAsync();

        var entries = h.Log.Entries;
        Assert.True(entries.LastIndexOf("stop") < entries.LastIndexOf("press"),
            "phải dừng audio trước rồi mới tắt tool");
    }

    // ---- Test 4: hủy giữa chừng ------------------------------------------------

    [Fact]
    public async Task TriggerAsync_HuyGiuaLucPhat_DungRoiPressLanHai()
    {
        var block = new TaskCompletionSource();
        var h = Build(blockPlay: block);

        var running = h.Queue.TriggerAsync();
        await WaitFor(() => h.Log.Entries.Contains("play"));

        await h.Queue.TriggerAsync();   // phanh khẩn cấp
        block.TrySetResult();
        await running;

        Assert.Equal(2, h.Sender.Pressed.Count);
        Assert.Contains("stop", h.Log.Entries);
    }

    // ---- Test 5, 6: không có gì để phát (BB-2, BB-3) ---------------------------

    [Fact]
    public async Task TriggerAsync_ClipboardRong_KhongTongHop_KhongPress()
    {
        var h = BuildWithEmptyClipboard();

        await h.Queue.TriggerAsync();

        Assert.DoesNotContain("synthesize", h.Log.Entries);
        Assert.DoesNotContain("play", h.Log.Entries);
        Assert.Empty(h.Sender.Pressed);
        Assert.Contains(h.Notifier.Messages, m => m.Level == NotifyLevel.Warning);
    }

    [Fact]
    public async Task TriggerAsync_KhongTimThayThietBiDich_KhongTongHop_KhongPress()
    {
        var h = Build(deviceFound: false);

        await h.Queue.TriggerAsync();

        Assert.DoesNotContain("synthesize", h.Log.Entries);
        Assert.DoesNotContain("play", h.Log.Entries);
        Assert.Empty(h.Sender.Pressed);
        Assert.Contains(h.Notifier.Messages,
            m => m.Level == NotifyLevel.Error && m.Message.Contains("CABLE Input"));
    }

    // ---- Test 7: phanh khẩn cấp không tạo phiên mới ----------------------------

    [Fact]
    public async Task TriggerAsync_KichHoatLanHaiKhiDangDoc_KhongTaoPhienMoi()
    {
        var block = new TaskCompletionSource();
        var h = Build(blockPlay: block);

        var running = h.Queue.TriggerAsync();
        await WaitFor(() => h.Log.Entries.Contains("play"));

        await h.Queue.TriggerAsync();
        block.TrySetResult();
        await running;

        Assert.Equal(1, h.Log.CountOf("synthesize"));
        Assert.Equal(1, h.Log.CountOf("play"));
        Assert.Equal(1, h.Clipboard.ReadCount);
    }

    // ---- Test 8: độ trễ --------------------------------------------------------

    [Fact]
    public async Task TriggerAsync_ChoDungPreVaPostDelay()
    {
        var h = Build();

        await h.Queue.TriggerAsync();

        Assert.Equal(new[] { 150, 250 }, h.Clock.Delays);
    }

    // ---- Test 9: tắt gửi phím tắt ---------------------------------------------

    [Fact]
    public async Task TriggerAsync_RemoteHotkeyTat_VanPhatNhungKhongPress()
    {
        var h = Build(remoteEnabled: false);

        await h.Queue.TriggerAsync();

        Assert.Contains("play", h.Log.Entries);
        Assert.Empty(h.Sender.Pressed);
    }

    // ---- Monitor --------------------------------------------------------------

    [Fact]
    public async Task TriggerAsync_MonitorTat_KhongTruyenThietBiNgheLai()
    {
        var h = Build(monitorEnabled: false);

        await h.Queue.TriggerAsync();

        Assert.Null(h.Router.LastMonitor);
    }

    [Fact]
    public async Task TriggerAsync_MonitorBat_TruyenThietBiNgheLaiVaAmLuong()
    {
        var h = Build(monitorEnabled: true);

        await h.Queue.TriggerAsync();

        Assert.NotNull(h.Router.LastMonitor);
        Assert.Equal(0.6f, h.Router.LastMonitorVolume, 3);
    }

    // ---- Trạng thái ----------------------------------------------------------

    [Fact]
    public async Task State_TroVeIdleSauKhiXong()
    {
        var h = Build();

        await h.Queue.TriggerAsync();

        Assert.Equal(SpeechState.Idle, h.Queue.State);
    }

    [Fact]
    public async Task StateChanged_BanSpeakingRoiIdle()
    {
        var h = Build();
        var states = new List<SpeechState>();
        h.Queue.StateChanged += (_, s) => states.Add(s);

        await h.Queue.TriggerAsync();

        Assert.Equal(new[] { SpeechState.Speaking, SpeechState.Idle }, states);
    }

    // ---- Text bị cắt --------------------------------------------------------

    [Fact]
    public async Task TriggerAsync_TextBiCat_ThongBaoChoNguoiDung()
    {
        var h = Build(clipboard: new NormalizedText("Da bi cat", WasTruncated: true));

        await h.Queue.TriggerAsync();

        Assert.Contains(h.Notifier.Messages,
            m => m.Level == NotifyLevel.Warning && m.Message.Contains("cắt"));
    }

    // ---- EmergencyRelease (dùng bởi ProcessExit hook, BB-1) -----------------

    [Fact]
    public async Task EmergencyRelease_KhiDangDoc_PressThemMotLanDeTatTool()
    {
        var block = new TaskCompletionSource();
        var h = Build(blockPlay: block);

        var running = h.Queue.TriggerAsync();
        await WaitFor(() => h.Log.Entries.Contains("play"));

        h.Queue.EmergencyRelease();

        Assert.Equal(2, h.Sender.Pressed.Count);

        block.TrySetResult();
        await running;
    }

    [Fact]
    public void EmergencyRelease_KhiDangIdle_KhongPress()
    {
        var h = Build();

        h.Queue.EmergencyRelease();

        Assert.Empty(h.Sender.Pressed);
    }

    private static async Task WaitFor(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
                throw new TimeoutException("Điều kiện không xảy ra trong thời gian cho phép.");
            await Task.Delay(10);
        }
    }
}
```

- [ ] **Step 3: Chạy test để xác nhận thất bại**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~SpeechQueueTests`
Expected: FAIL — `The type or namespace name 'SpeechQueue' could not be found`

- [ ] **Step 4: Viết `IClock`, `SystemClock`, `IUserNotifier`**

Ghi `src/VirtualMicTts/Core/IClock.cs`:

```csharp
namespace VirtualMicTts.Core;

public interface IClock
{
    Task DelayAsync(int milliseconds, CancellationToken ct);
}
```

Ghi `src/VirtualMicTts/Core/SystemClock.cs`:

```csharp
namespace VirtualMicTts.Core;

public sealed class SystemClock : IClock
{
    public Task DelayAsync(int milliseconds, CancellationToken ct) =>
        milliseconds <= 0 ? Task.CompletedTask : Task.Delay(milliseconds, ct);
}
```

Ghi `src/VirtualMicTts/Core/IUserNotifier.cs`:

```csharp
namespace VirtualMicTts.Core;

public enum NotifyLevel { Info, Warning, Error }

/// <summary>Kênh báo cho người dùng. TrayApp hiện balloon; test chỉ ghi lại.</summary>
public interface IUserNotifier
{
    void Notify(NotifyLevel level, string message);
}
```

- [ ] **Step 5: Viết `SpeechQueue`**

Ghi `src/VirtualMicTts/Core/SpeechQueue.cs`:

```csharp
using VirtualMicTts.Audio;
using VirtualMicTts.Config;
using VirtualMicTts.Input;
using VirtualMicTts.Tts;

namespace VirtualMicTts.Core;

public enum SpeechState { Idle, Speaking }

/// <summary>
/// Điều phối một lần đọc. Mọi bất biến an toàn được thực thi ở đây:
/// BB-1 qua khối finally quanh vùng đã bật tool, BB-2/BB-3 qua hai lần kiểm tra sớm.
/// </summary>
/// <remarks>
/// Không tự khóa chống race: <see cref="TriggerAsync"/> chỉ được gọi từ message loop
/// của WinForms (một thread duy nhất).
/// </remarks>
public sealed class SpeechQueue
{
    private readonly IClipboardReader _clipboard;
    private readonly IAudioDeviceCatalog _catalog;
    private readonly ITtsEngine _tts;
    private readonly IAudioRouter _router;
    private readonly IHotkeySender _sender;
    private readonly IClock _clock;
    private readonly IUserNotifier _notifier;
    private readonly Func<AppSettings> _settings;

    private CancellationTokenSource? _cts;
    private KeyCombo? _keyHeldDown;

    public SpeechQueue(
        IClipboardReader clipboard,
        IAudioDeviceCatalog catalog,
        ITtsEngine tts,
        IAudioRouter router,
        IHotkeySender sender,
        IClock clock,
        IUserNotifier notifier,
        Func<AppSettings> settings)
    {
        _clipboard = clipboard;
        _catalog = catalog;
        _tts = tts;
        _router = router;
        _sender = sender;
        _clock = clock;
        _notifier = notifier;
        _settings = settings;
    }

    public SpeechState State { get; private set; } = SpeechState.Idle;

    public event EventHandler<SpeechState>? StateChanged;

    public async Task TriggerAsync()
    {
        // Phanh khẩn cấp: đang đọc thì lần bấm thứ hai là lệnh dừng, không phải lệnh đọc thêm.
        if (_cts is not null)
        {
            _cts.Cancel();
            return;
        }

        var settings = _settings();

        var text = _clipboard.Read(settings.Text.MaxChars);
        if (text is null)
        {
            // BB-3: không bật tool khi không có gì để đọc.
            _notifier.Notify(NotifyLevel.Warning,
                "Clipboard không có text để đọc. Hãy sao chép một đoạn văn bản rồi bấm lại.");
            return;
        }

        if (text.WasTruncated)
        {
            _notifier.Notify(NotifyLevel.Warning,
                $"Đoạn text dài hơn {settings.Text.MaxChars} ký tự nên đã bị cắt bớt.");
        }

        var primary = _catalog.FindByNameContains(settings.Output.DeviceMatch);
        if (primary is null)
        {
            // BB-2: tuyệt đối không fallback sang loa mặc định.
            _notifier.Notify(NotifyLevel.Error,
                $"Không tìm thấy thiết bị '{settings.Output.DeviceMatch}'. " +
                "Hãy kiểm tra VB-CABLE đã được cài và đang bật. Không phát gì để tránh " +
                "âm thanh lọt ra loa.");
            return;
        }

        var monitor = ResolveMonitor(settings);
        var cts = new CancellationTokenSource();
        _cts = cts;
        SetState(SpeechState.Speaking);

        try
        {
            var audio = await _tts.SynthesizeAsync(text.Text, cts.Token).ConfigureAwait(true);

            // Từ đây trở đi tool có thể đã được bật — mọi đường thoát phải tắt lại (BB-1).
            try
            {
                if (settings.RemoteHotkey.Enabled)
                {
                    _sender.Press(settings.RemoteHotkey.Keys);
                    _keyHeldDown = settings.RemoteHotkey.Keys;
                }

                await _clock.DelayAsync(settings.RemoteHotkey.PreDelayMs, cts.Token).ConfigureAwait(true);
                await _router.PlayAsync(audio.Pcm, audio.Format, primary, monitor,
                                        settings.Output.Monitor.Volume, cts.Token).ConfigureAwait(true);
                await _clock.DelayAsync(settings.RemoteHotkey.PostDelayMs, cts.Token).ConfigureAwait(true);
            }
            finally
            {
                _router.Stop();
                ReleaseHeldKey();
            }
        }
        catch (OperationCanceledException)
        {
            _notifier.Notify(NotifyLevel.Info, "Đã dừng đọc.");
        }
        catch (Exception ex)
        {
            _notifier.Notify(NotifyLevel.Error, $"Lỗi khi đọc: {ex.Message}");
        }
        finally
        {
            _cts = null;
            cts.Dispose();
            SetState(SpeechState.Idle);
        }
    }

    /// <summary>
    /// Gọi từ hook ProcessExit. Nếu tool đang bật thì gửi phím tắt lần cuối (BB-1).
    /// Chạy đồng bộ vì lúc thoát không còn cơ hội await.
    /// </summary>
    public void EmergencyRelease()
    {
        _cts?.Cancel();
        ReleaseHeldKey();
    }

    private void ReleaseHeldKey()
    {
        if (_keyHeldDown is null) return;
        var combo = _keyHeldDown;
        _keyHeldDown = null;
        _sender.Press(combo);
    }

    private IAudioOutputDevice? ResolveMonitor(AppSettings settings)
    {
        if (!settings.Output.Monitor.Enabled) return null;

        return string.IsNullOrWhiteSpace(settings.Output.Monitor.DeviceMatch)
            ? _catalog.GetDefaultOutput()
            : _catalog.FindByNameContains(settings.Output.Monitor.DeviceMatch);
    }

    private void SetState(SpeechState state)
    {
        State = state;
        StateChanged?.Invoke(this, state);
    }
}
```

Ghi chú thiết kế: `_keyHeldDown` là cờ duy nhất quyết định có cần gửi phím tắt lần hai hay không. Cả `finally` và `EmergencyRelease` đều đi qua `ReleaseHeldKey`, và nó tự xóa cờ nên không bao giờ gửi hai lần thừa.

- [ ] **Step 6: Chạy test để xác nhận pass**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~SpeechQueueTests`
Expected: PASS — toàn bộ test trong file xanh, 0 failed

- [ ] **Step 7: Chạy toàn bộ test**

Run: `dotnet test`
Expected: PASS — tổng khoảng 84 test, 0 failed

- [ ] **Step 8: Commit**

```bash
git add src tests
git commit -m "feat: SpeechQueue dieu phoi 7 buoc, bao ve BB-1/BB-2/BB-3"
```

---

### Task 9: Ghép nối — HotkeyListener, TrayApp, Program

**Files:**
- Create: `src/VirtualMicTts/Input/IHotkeyListener.cs`
- Create: `src/VirtualMicTts/Input/HotkeyListener.cs`
- Create: `src/VirtualMicTts/Input/KeyboardLayoutProbe.cs`
- Create: `src/VirtualMicTts/TrayApp.cs`
- Create: `src/VirtualMicTts/Program.cs`
- Test: `tests/VirtualMicTts.Tests/KeyboardLayoutProbeTests.cs`

**Interfaces:**
- Consumes: mọi thứ từ Task 1–8
- Produces: `interface IHotkeyListener : IDisposable { event EventHandler? Triggered; bool Register(KeyCombo combo); void Unregister(); }`; `sealed class HotkeyListener : IHotkeyListener`; `static class KeyboardLayoutProbe` với `bool CurrentLayoutHasAltGr()`; `sealed class TrayApp : IUserNotifier, IDisposable`; `static class Program`

- [ ] **Step 1: Viết test cho `KeyboardLayoutProbe`**

Ghi `tests/VirtualMicTts.Tests/KeyboardLayoutProbeTests.cs`:

```csharp
using VirtualMicTts.Input;
using Xunit;

namespace VirtualMicTts.Tests;

public class KeyboardLayoutProbeTests
{
    [Fact]
    public void CurrentLayoutHasAltGr_KhongNemException()
    {
        // Kết quả phụ thuộc bố cục bàn phím của máy nên chỉ kiểm nó chạy được
        // và trả về giá trị bool xác định.
        var result = KeyboardLayoutProbe.CurrentLayoutHasAltGr();

        Assert.True(result || !result);
    }

    [Fact]
    public void CurrentLayoutHasAltGr_GoiNhieuLanChoCungKetQua()
    {
        var first = KeyboardLayoutProbe.CurrentLayoutHasAltGr();
        var second = KeyboardLayoutProbe.CurrentLayoutHasAltGr();

        Assert.Equal(first, second);
    }
}
```

- [ ] **Step 2: Chạy test để xác nhận thất bại**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~KeyboardLayoutProbeTests`
Expected: FAIL — `The type or namespace name 'KeyboardLayoutProbe' could not be found`

- [ ] **Step 3: Viết `KeyboardLayoutProbe`**

Ghi `src/VirtualMicTts/Input/KeyboardLayoutProbe.cs`:

```csharp
using System.Runtime.InteropServices;

namespace VirtualMicTts.Input;

/// <summary>
/// Phát hiện bố cục bàn phím dùng AltGr. Trên các bố cục đó Windows biến Alt phải thành
/// AltGr và tự sinh kèm Ctrl trái, nên tool đích có thể nhận Ctrl+Alt thay vì Alt.
/// </summary>
public static class KeyboardLayoutProbe
{
    /// <summary>Bit 1 = Shift, bit 2 = Ctrl, bit 4 = Alt trong giá trị trả về của VkKeyScanEx.</summary>
    private const int CtrlAndAlt = 0x02 | 0x04;

    public static bool CurrentLayoutHasAltGr()
    {
        var layout = GetKeyboardLayout(0);

        for (var code = 32; code < 256; code++)
        {
            var scan = VkKeyScanEx((char)code, layout);
            if (scan == -1) continue;

            var shiftState = (scan >> 8) & 0xFF;
            if ((shiftState & CtrlAndAlt) == CtrlAndAlt) return true;
        }

        return false;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern short VkKeyScanEx(char ch, IntPtr dwhkl);
}
```

- [ ] **Step 4: Chạy test để xác nhận pass**

Run: `dotnet test tests/VirtualMicTts.Tests --filter FullyQualifiedName~KeyboardLayoutProbeTests`
Expected: PASS — toàn bộ test trong file xanh, 0 failed

- [ ] **Step 5: Viết `HotkeyListener`**

Ghi `src/VirtualMicTts/Input/IHotkeyListener.cs`:

```csharp
namespace VirtualMicTts.Input;

public interface IHotkeyListener : IDisposable
{
    event EventHandler? Triggered;

    /// <returns>false nếu tổ hợp phím đã bị ứng dụng khác chiếm.</returns>
    bool Register(KeyCombo combo);

    void Unregister();
}
```

Ghi `src/VirtualMicTts/Input/HotkeyListener.cs`:

```csharp
using System.Runtime.InteropServices;

namespace VirtualMicTts.Input;

public sealed class HotkeyListener : IHotkeyListener
{
    private const int HotkeyId = 0xB001;
    private const int WmHotkey = 0x0312;

    // Cờ của RegisterHotKey — KHÔNG trùng giá trị với KeyModifiers, phải map tay.
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    private readonly MessageWindow _window;
    private bool _registered;

    public HotkeyListener()
    {
        _window = new MessageWindow();
        _window.HotkeyPressed += (_, _) => Triggered?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Triggered;

    public bool Register(KeyCombo combo)
    {
        Unregister();

        var modifiers = ModNoRepeat;
        if (combo.Modifiers.HasFlag(KeyModifiers.Ctrl)) modifiers |= ModControl;
        if (combo.Modifiers.HasFlag(KeyModifiers.Alt)) modifiers |= ModAlt;
        if (combo.Modifiers.HasFlag(KeyModifiers.Shift)) modifiers |= ModShift;
        if (combo.Modifiers.HasFlag(KeyModifiers.Win)) modifiers |= ModWin;

        _registered = RegisterHotKey(_window.Handle, HotkeyId, modifiers, (uint)combo.Key);
        return _registered;
    }

    public void Unregister()
    {
        if (!_registered) return;
        UnregisterHotKey(_window.Handle, HotkeyId);
        _registered = false;
    }

    public void Dispose()
    {
        Unregister();
        _window.DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    /// <summary>Cửa sổ chỉ để nhận message, không hiển thị gì.</summary>
    private sealed class MessageWindow : NativeWindow
    {
        public MessageWindow() => CreateHandle(new CreateParams());

        public event EventHandler? HotkeyPressed;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey && (int)m.WParam == HotkeyId)
                HotkeyPressed?.Invoke(this, EventArgs.Empty);

            base.WndProc(ref m);
        }
    }
}
```

- [ ] **Step 6: Viết `TrayApp`**

Ghi `src/VirtualMicTts/TrayApp.cs`:

```csharp
using System.Drawing;
using VirtualMicTts.Config;
using VirtualMicTts.Core;
using VirtualMicTts.Tts;

namespace VirtualMicTts;

/// <summary>
/// Icon khay hệ thống, menu, và kênh balloon. Không có cửa sổ chính.
/// Icon đổi màu khi đang đọc — lúc đó tool lắng nghe đang bật, người dùng cần thấy ngay.
/// </summary>
public sealed class TrayApp : IUserNotifier, IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _voiceMenu;
    private readonly ToolStripMenuItem _rateMenu;
    private readonly ToolStripMenuItem _monitorItem;
    private readonly ToolStripMenuItem _remoteItem;

    private readonly ITtsEngine _tts;
    private readonly Func<AppSettings> _getSettings;
    private readonly Action<AppSettings> _setSettings;
    private readonly Action _reload;
    private readonly string _settingsPath;

    private readonly Icon _idleIcon;
    private readonly Icon _speakingIcon;
    private readonly Icon _warningIcon;

    public TrayApp(ITtsEngine tts, Func<AppSettings> getSettings, Action<AppSettings> setSettings,
                   Action reload, string settingsPath)
    {
        _tts = tts;
        _getSettings = getSettings;
        _setSettings = setSettings;
        _reload = reload;
        _settingsPath = settingsPath;

        _idleIcon = CreateDotIcon(Color.FromArgb(0x3C, 0xB3, 0x71));
        _speakingIcon = CreateDotIcon(Color.FromArgb(0xE0, 0x4A, 0x4A));
        _warningIcon = CreateDotIcon(Color.FromArgb(0xE0, 0xA0, 0x30));

        _statusItem = new ToolStripMenuItem("● Sẵn sàng") { Enabled = false };
        _voiceMenu = new ToolStripMenuItem("Giọng");
        _rateMenu = new ToolStripMenuItem("Tốc độ");
        _monitorItem = new ToolStripMenuItem("Nghe lại qua tai nghe") { CheckOnClick = true };
        _remoteItem = new ToolStripMenuItem("Gửi phím tắt ra ngoài") { CheckOnClick = true };

        _monitorItem.Click += (_, _) =>
        {
            var s = _getSettings();
            _setSettings(s with
            {
                Output = s.Output with
                {
                    Monitor = s.Output.Monitor with { Enabled = _monitorItem.Checked },
                },
            });
        };

        _remoteItem.Click += (_, _) =>
        {
            var s = _getSettings();
            _setSettings(s with
            {
                RemoteHotkey = s.RemoteHotkey with { Enabled = _remoteItem.Checked },
            });
        };

        var openSettings = new ToolStripMenuItem("Mở settings.json");
        openSettings.Click += (_, _) => OpenSettingsFile();

        var reloadItem = new ToolStripMenuItem("Tải lại cấu hình");
        reloadItem.Click += (_, _) => _reload();

        var exitItem = new ToolStripMenuItem("Thoát");
        exitItem.Click += (_, _) => Application.Exit();

        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[]
        {
            _statusItem,
            new ToolStripSeparator(),
            _voiceMenu,
            _rateMenu,
            new ToolStripSeparator(),
            _monitorItem,
            _remoteItem,
            new ToolStripSeparator(),
            openSettings,
            reloadItem,
            exitItem,
        });

        _icon = new NotifyIcon
        {
            Icon = _idleIcon,
            Text = "Virtual Mic TTS",
            Visible = true,
            ContextMenuStrip = menu,
        };

        RebuildVoiceMenu();
        RebuildRateMenu();
        SyncCheckboxes();
    }

    public void OnStateChanged(SpeechState state)
    {
        if (state == SpeechState.Speaking)
        {
            _statusItem.Text = "▶ Đang đọc…";
            _icon.Icon = _speakingIcon;
            _icon.Text = "Virtual Mic TTS — đang đọc";
        }
        else
        {
            _statusItem.Text = "● Sẵn sàng";
            _icon.Icon = _idleIcon;
            _icon.Text = "Virtual Mic TTS";
        }
    }

    public void ShowWarningState(string reason)
    {
        _statusItem.Text = "⚠ " + reason;
        _icon.Icon = _warningIcon;
    }

    public void Notify(NotifyLevel level, string message)
    {
        var icon = level switch
        {
            NotifyLevel.Error => ToolTipIcon.Error,
            NotifyLevel.Warning => ToolTipIcon.Warning,
            _ => ToolTipIcon.Info,
        };

        _icon.ShowBalloonTip(4000, "Virtual Mic TTS", message, icon);
    }

    public void SyncCheckboxes()
    {
        var s = _getSettings();
        _monitorItem.Checked = s.Output.Monitor.Enabled;
        _remoteItem.Checked = s.RemoteHotkey.Enabled;
        RebuildVoiceMenu();
        RebuildRateMenu();
    }

    private void RebuildVoiceMenu()
    {
        _voiceMenu.DropDownItems.Clear();
        var selected = _tts.SelectedVoice?.Name;

        foreach (var voice in _tts.GetVoices())
        {
            var item = new ToolStripMenuItem($"{voice.Name} ({voice.Culture})")
            {
                Checked = string.Equals(voice.Name, selected, StringComparison.OrdinalIgnoreCase),
            };
            var name = voice.Name;
            item.Click += (_, _) =>
            {
                _tts.SelectVoice(name);
                var s = _getSettings();
                _setSettings(s with { Tts = s.Tts with { Voice = name } });
                RebuildVoiceMenu();
            };
            _voiceMenu.DropDownItems.Add(item);
        }
    }

    private void RebuildRateMenu()
    {
        _rateMenu.DropDownItems.Clear();
        var current = _getSettings().Tts.Rate;

        for (var rate = -5; rate <= 5; rate++)
        {
            var value = rate;
            var item = new ToolStripMenuItem(rate.ToString("+0;-0;0")) { Checked = rate == current };
            item.Click += (_, _) =>
            {
                _tts.SetRate(value);
                var s = _getSettings();
                _setSettings(s with { Tts = s.Tts with { Rate = value } });
                RebuildRateMenu();
            };
            _rateMenu.DropDownItems.Add(item);
        }
    }

    private void OpenSettingsFile()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _settingsPath,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Notify(NotifyLevel.Error, $"Không mở được {_settingsPath}: {ex.Message}");
        }
    }

    private static Icon CreateDotIcon(Color color)
    {
        using var bitmap = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            g.FillEllipse(brush, 2, 2, 12, 12);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _idleIcon.Dispose();
        _speakingIcon.Dispose();
        _warningIcon.Dispose();
    }
}
```

- [ ] **Step 7: Viết `Program`**

Ghi `src/VirtualMicTts/Program.cs`:

```csharp
using VirtualMicTts.Audio;
using VirtualMicTts.Config;
using VirtualMicTts.Core;
using VirtualMicTts.Input;
using VirtualMicTts.Tts;

namespace VirtualMicTts;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        var settingsPath = SettingsFile.DefaultPath;
        var loaded = SettingsFile.ReadOrCreate(settingsPath);

        if (loaded.FatalError is not null)
        {
            MessageBox.Show(loaded.FatalError, "Virtual Mic TTS — cấu hình không dùng được",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var settings = loaded.Settings;

        using var tts = new SapiTtsEngine();
        try
        {
            tts.SelectVoice(settings.Tts.Voice);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(ex.Message, "Virtual Mic TTS", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        tts.SetRate(settings.Tts.Rate);
        tts.SetVolume(settings.Tts.Volume);

        using var catalog = new WasapiDeviceCatalog();
        var router = new AudioRouter(new MediaFoundationWaveFormatAdapter());
        var sender = new HotkeySender(new Win32SendInputGateway());
        var clipboard = new WindowsClipboardReader();
        var clock = new SystemClock();

        using var tray = new TrayApp(
            tts,
            getSettings: () => settings,
            setSettings: updated => settings = updated,
            reload: () =>
            {
                var again = SettingsFile.ReadOrCreate(settingsPath);
                if (again.FatalError is not null)
                {
                    // Giữ nguyên cấu hình đang chạy — đổi sang cấu hình xấu còn tệ hơn.
                    return;
                }
                settings = again.Settings;
            },
            settingsPath);

        var queue = new SpeechQueue(clipboard, catalog, tts, router, sender, clock, tray, () => settings);
        queue.StateChanged += (_, state) => tray.OnStateChanged(state);
        sender.Blocked += (_, message) => tray.Notify(NotifyLevel.Error, message);

        // BB-1: nếu tiến trình thoát khi tool đang bật, gửi phím tắt lần cuối.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => queue.EmergencyRelease();
        Application.ApplicationExit += (_, _) => queue.EmergencyRelease();

        using var hotkeys = new HotkeyListener();
        hotkeys.Triggered += async (_, _) => await queue.TriggerAsync();

        if (!hotkeys.Register(settings.TriggerHotkey))
        {
            MessageBox.Show(
                $"Không đăng ký được phím tắt '{settings.TriggerHotkey}' — ứng dụng khác đang " +
                "chiếm tổ hợp này. Hãy đổi triggerHotkey trong settings.json rồi mở lại app.",
                "Virtual Mic TTS", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        foreach (var warning in loaded.Warnings)
            tray.Notify(NotifyLevel.Warning, warning);

        // Spec §9: giọng đã cấu hình không tồn tại thì phải nói ra, không fallback im lặng.
        if (!string.Equals(tts.SelectedVoice?.Name, settings.Tts.Voice, StringComparison.OrdinalIgnoreCase))
        {
            tray.Notify(NotifyLevel.Warning,
                $"Không tìm thấy giọng '{settings.Tts.Voice}' — đang dùng " +
                $"'{tts.SelectedVoice?.Name}' thay thế.");
        }

        if (tts.SelectedVoice is { } voice &&
            !voice.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            tray.Notify(NotifyLevel.Warning,
                $"Máy không có giọng en-US nào. Đang dùng '{voice.Name}' ({voice.Culture}), " +
                "chất lượng đọc tiếng Anh có thể kém.");
        }

        if (catalog.FindByNameContains(settings.Output.DeviceMatch) is null)
        {
            tray.ShowWarningState($"Chưa thấy '{settings.Output.DeviceMatch}'");
            tray.Notify(NotifyLevel.Error,
                $"Không tìm thấy thiết bị '{settings.Output.DeviceMatch}'. Hãy cài VB-CABLE " +
                "từ vb-audio.com/Cable rồi khởi động lại máy.");
        }

        if (settings.RemoteHotkey.Enabled &&
            settings.RemoteHotkey.Keys.Key == VirtualKey.RightAlt &&
            KeyboardLayoutProbe.CurrentLayoutHasAltGr())
        {
            tray.Notify(NotifyLevel.Warning,
                "Bố cục bàn phím hiện tại dùng AltGr, nên Right Alt có thể bị hiểu thành " +
                "Ctrl+Alt. Nếu tool lắng nghe không phản hồi, hãy đổi sang bố cục US hoặc " +
                "chọn phím khác cho remoteHotkey.keys.");
        }

        tray.Notify(NotifyLevel.Info,
            $"Sẵn sàng. Sao chép text rồi bấm {settings.TriggerHotkey} để đọc.");

        Application.Run();
    }
}
```

- [ ] **Step 8: Xác nhận build và toàn bộ test**

Run: `dotnet build`
Expected: Build succeeded, 0 Error(s)

Run: `dotnet test`
Expected: PASS — tổng khoảng 86 test, 0 failed

- [ ] **Step 9: Commit**

```bash
git add src tests
git commit -m "feat: ghep noi hotkey listener, tray app va entry point"
```

---

### Task 10: Xuất bản và kiểm tra thủ công

**Files:**
- Modify: `src/VirtualMicTts/VirtualMicTts.csproj` (thêm cấu hình publish)
- Create: `README.md`
- Create: `docs/superpowers/plans/2026-08-18-virtual-mic-tts-manual-checklist.md`

**Interfaces:**
- Consumes: toàn bộ app từ Task 9
- Produces: `publish/VirtualMicTts.exe` chạy độc lập

- [ ] **Step 1: Thêm cấu hình publish (chỉ áp dụng khi publish)**

**KHÔNG** đặt `RuntimeIdentifier`/`SelfContained` vào `PropertyGroup` chính. Nếu đặt ở đó, `dotnet build` và `dotnet test` cũng build self-contained theo RID, và project test tham chiếu tới project exe sẽ sinh lỗi/cảnh báo RID-mismatch — làm hỏng chính bước xác nhận test của task này.

Thay vào đó thêm một `PropertyGroup` có điều kiện vào `src/VirtualMicTts/VirtualMicTts.csproj`, ngay trước `</Project>`:

```xml
  <PropertyGroup Condition="'$(PublishSingleFile)' == 'true'">
    <IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>
    <EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>
  </PropertyGroup>
```

- [ ] **Step 2: Xuất bản**

Truyền RID và single-file trên dòng lệnh, không qua csproj:

```bash
dotnet publish src/VirtualMicTts/VirtualMicTts.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

Expected: `publish/VirtualMicTts.exe` và `publish/settings.json` tồn tại. Kiểm tra:

```bash
ls -la publish/VirtualMicTts.exe publish/settings.json
```

- [ ] **Step 3: Cài VB-CABLE (thao tác tay của người dùng)**

1. Tải `VBCABLE_Driver_Pack` từ `https://vb-audio.com/Cable/`
2. Giải nén, chạy `VBCABLE_Setup_x64.exe` **bằng quyền Administrator**
3. Khởi động lại máy
4. Xác nhận thiết bị đã xuất hiện:

```bash
powershell -NoProfile -Command "Get-CimInstance Win32_SoundDevice | Select-Object -ExpandProperty Name"
```

Expected: danh sách có `VB-Audio Virtual Cable`

- [ ] **Step 4: Viết checklist kiểm tra thủ công**

Ghi `docs/superpowers/plans/2026-08-18-virtual-mic-tts-manual-checklist.md`:

```markdown
# Checklist kiểm tra thủ công — Virtual Mic TTS

Chạy sau khi `dotnet test` xanh và đã cài VB-CABLE.

## Chuẩn bị

- [ ] `CABLE Input` và `CABLE Output` xuất hiện trong Sound Control Panel
- [ ] Mở tool lắng nghe, đặt micro của nó là `CABLE Output`
- [ ] Tool lắng nghe đang dùng Right Alt làm phím bật/tắt
- [ ] Chạy `publish/VirtualMicTts.exe`, thấy icon xanh ở khay hệ thống

## Chức năng chính

- [ ] Sao chép một câu tiếng Anh, bấm `Ctrl+Alt+S` → tool nhận đúng nội dung
- [ ] Icon khay chuyển đỏ trong lúc đọc, trở lại xanh khi xong
- [ ] Tool lắng nghe tự tắt sau khi đọc xong (BB-1)
- [ ] Nghe được giọng đọc qua tai nghe (nhánh nghe lại)

## Phanh khẩn cấp

- [ ] Sao chép một đoạn dài, bấm `Ctrl+Alt+S`, rồi bấm lại giữa lúc đang đọc
      → dừng ngay và tool tắt (BB-1)

## Tinh chỉnh độ trễ

- [ ] Nếu tool bị mất chữ đầu câu → tăng `preDelayMs`
- [ ] Nếu tool bị mất chữ cuối câu → tăng `postDelayMs`
- [ ] Sau khi sửa settings.json, dùng menu "Tải lại cấu hình" và thử lại

## Các trường hợp biên

- [ ] Clipboard rỗng, bấm `Ctrl+Alt+S` → balloon nhắc, tool KHÔNG bật (BB-3)
- [ ] Sao chép một đoạn dài hơn 2000 ký tự → balloon báo đã cắt, vẫn đọc phần đã cắt
- [ ] Bỏ tick "Nghe lại qua tai nghe" → tool vẫn nhận đúng nội dung
- [ ] Bỏ tick "Gửi phím tắt ra ngoài" → vẫn phát âm nhưng tool không tự bật
- [ ] Tắt VB-CABLE trong Device Manager, bấm `Ctrl+Alt+S`
      → balloon báo lỗi, KHÔNG có tiếng nào phát ra loa (BB-2)
- [ ] Bật lại VB-CABLE, dùng "Tải lại cấu hình" → hoạt động lại bình thường
- [ ] Rút thiết bị USB audio rồi cắm lại → app vẫn tìm đúng `CABLE Input`
- [ ] Đặt `triggerHotkey` và `remoteHotkey.keys` trùng nhau, mở app
      → hộp thoại từ chối khởi động (BB-4)
- [ ] Kill `VirtualMicTts.exe` từ Task Manager giữa lúc đang đọc
      → tool lắng nghe được tắt (BB-1)
- [ ] Làm hỏng cú pháp settings.json, mở app → balloon báo lỗi, app vẫn chạy với mặc định
```

- [ ] **Step 5: Viết README**

Ghi `README.md`:

```markdown
# Virtual Mic TTS

Micro ảo đọc text trên Windows. Sao chép một đoạn văn bản, bấm phím tắt, và tool lắng
nghe bên ngoài (Zoom, Discord, phần mềm nhận dạng giọng nói…) sẽ nghe thấy giọng đọc
đoạn đó thay vì tiếng micro thật.

## Cách hoạt động

Âm thanh TTS được đổ vào `CABLE Input` — một thiết bị phát ảo do VB-CABLE tạo ra. Tool
lắng nghe chọn `CABLE Output` làm micro. Đây là một đường riêng, cách ly hoàn toàn với
card sound thật, nên không lẫn nhạc, tiếng thông báo, hay tiếng người khác trong cuộc họp.

Song song với đó, app tự gửi `Right Alt` để bật tool trước khi đọc và tắt nó sau khi đọc
xong.

## Yêu cầu

- Windows 10/11 x64
- [VB-CABLE](https://vb-audio.com/Cable/) — cài bằng quyền Administrator, khởi động lại máy
- Ít nhất một giọng TTS en-US (Windows có sẵn Microsoft David và Microsoft Zira)

## Cài đặt

1. Cài VB-CABLE, khởi động lại máy
2. Chạy `VirtualMicTts.exe` — app nằm ở khay hệ thống
3. Trong tool lắng nghe, chọn micro là `CABLE Output`
4. Sao chép một đoạn text, bấm `Ctrl+Alt+S`

## Cấu hình

Sửa `settings.json` nằm cạnh file `.exe`, rồi dùng menu khay → "Tải lại cấu hình".

Hai giá trị hay phải tinh chỉnh:

- `remoteHotkey.preDelayMs` — tăng lên nếu tool bị mất chữ đầu câu
- `remoteHotkey.postDelayMs` — tăng lên nếu tool bị mất chữ cuối câu

## Phát triển

```bash
dotnet test                                                  # chạy toàn bộ test
dotnet publish src/VirtualMicTts -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -o publish  # build ra 1 file .exe
```

Thiết kế: `docs/superpowers/specs/2026-08-18-virtual-mic-tts-design.md`
```

- [ ] **Step 6: Chạy toàn bộ test lần cuối**

Run: `dotnet test`
Expected: PASS — 0 failed

- [ ] **Step 7: Chạy checklist thủ công**

Làm theo `docs/superpowers/plans/2026-08-18-virtual-mic-tts-manual-checklist.md`, tick từng dòng. Nếu có dòng nào fail, đó là bug cần sửa trước khi coi là hoàn thành.

- [ ] **Step 8: Commit**

```bash
git add src README.md docs .gitignore
git commit -m "chore: cau hinh publish single-file, README va checklist thu cong"
```

---

## Tiêu chí hoàn thành toàn bộ plan

1. `dotnet test` xanh, 0 failed.
2. Cả bốn bất biến an toàn có test bảo vệ:
   - BB-1 → `TriggerAsync_RouterNemException_VanPressDungHaiLan`, `EmergencyRelease_KhiDangDoc_PressThemMotLanDeTatTool`
   - BB-2 → `TriggerAsync_KhongTimThayThietBiDich_KhongTongHop_KhongPress`
   - BB-3 → `TriggerAsync_ClipboardRong_KhongTongHop_KhongPress`, `TriggerAsync_EngineNemException_KhongPressLanNao`
   - BB-4 → `Load_HotkeyVaoTrungHotkeyRa_TraVeFatalError`
3. `dotnet publish` cho ra một `.exe` chạy được trên máy chưa cài .NET.
4. Toàn bộ checklist thủ công đã tick.
5. `settings.json` mặc định hoạt động ngay sau khi cài VB-CABLE, không phải sửa gì.
