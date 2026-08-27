# Mixed-Language TTS Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Đọc được văn bản lẫn tiếng Việt–tiếng Anh bằng giọng `vi-VN Microsoft An`, tự chọn giọng theo ngôn ngữ chủ đạo của văn bản.

**Architecture:** Thay `System.Speech` (SAPI5, chỉ thấy 12 giọng) bằng WinRT `Windows.Media.SpeechSynthesis` (thấy 31 giọng, gồm vi-VN). Thêm `LanguageDetector` là hàm thuần đếm dấu tiếng Việt. Engine tự tra giọng theo ngôn ngữ nhận được. **`SpeechQueue` không bị sửa một dòng nào** — bốn bất biến an toàn BB-1..BB-4 và 25 test quanh nó đứng nguyên.

**Tech Stack:** C# / .NET 8, TFM `net8.0-windows10.0.19041.0`, WinRT `Windows.Media.SpeechSynthesis`, NAudio 2.2.1, WinForms, xUnit 2.9.2 (fake viết tay, KHÔNG dùng Moq/NSubstitute/FluentAssertions).

**Spec:** `docs/superpowers/specs/2026-08-27-mixed-language-tts-design.md`

## Global Constraints

- Nhánh làm việc: `feat/virtual-mic-tts` tại chỗ trong `D:\example`. Không tạo worktree.
- **Mọi lệnh dotnet phải tự thêm PATH** — PATH của process gọi lệnh còn cũ:
  Bash: `export PATH="/c/Program Files/dotnet:$PATH" && dotnet ...`
  PowerShell: `& "C:\Program Files\dotnet\dotnet.exe" ...`
- Mọi text hiển thị cho người dùng và mọi comment trong code: **tiếng Việt có dấu đầy đủ**.
- Thông điệp commit: **ASCII không dấu** (quy ước có chủ ý của dự án, xem `git log`).
- Test framework: xUnit + fake viết tay. **Không thêm thư viện mock/assertion nào.**
- Mốc bắt đầu: 122/122 test xanh tại commit `4cdb7ff`. Sau mỗi task, tổng số test chỉ được tăng.
- TFM đích: `net8.0-windows10.0.19041.0` cho **cả hai** csproj (src và tests). Đã kiểm chứng
  bằng spike: TFM này + WinRT + NAudio 2.2.1 biên dịch sạch, 0 cảnh báo.
- Tên giọng tiếng Việt đã xác nhận bằng đo thực: `DisplayName` = `Microsoft An`,
  `Language` = `vi-VN`, token `MSTTS_V110_viVN_An`.
- `ITtsEngine.SetRate` giữ hợp đồng `-10..10`. Tray chỉ phơi ra `-5..5`.

### Sai lệch có chủ ý so với spec

Spec §3.1 ghi thang tốc độ đích là `0.5..6.0` (đó là dải mà WinRT API cho phép). Kế hoạch này
map sang **`0.5..3.0`**, không dùng hết dải. Lý do: audio này nuôi một bộ ASR, không nuôi tai
người — đọc quá nhanh làm giảm độ chính xác phiên âm, nên `6.0` là giá trị không dùng được cho
mục đích của app. `rate=10` → `3.0` (nhanh rõ rệt nhưng còn nghe được), `rate=5` → `2.0`.
Task 9 cập nhật lại spec cho khớp.

Sai lệch thứ hai: spec §6 ghi `voiceByLanguage` là một `IReadOnlyDictionary` **trong
`TtsSettings`**. Kế hoạch dùng hai trường `string VoiceVi` / `string VoiceEn`, còn **hình dạng
JSON giữ nguyên như spec**. Lý do đầy đủ ở đầu Task 5 — tóm lại: `AppSettings` là `record`, và
record so sánh từ điển bằng tham chiếu nên 5 test đang có sẽ đỏ.

---

### Task 1: `LanguageDetector`

Hàm thuần, không phụ thuộc WinRT nên làm được ngay trên TFM hiện tại. Tách riêng làm task đầu
để bộ test của nó chạy trước khi TFM thay đổi — nếu Task 2 làm vỡ gì thì đã có mốc so sánh.

**Files:**
- Create: `src/VirtualMicTts/Tts/LanguageDetector.cs`
- Test: `tests/VirtualMicTts.Tests/LanguageDetectorTests.cs`

**Interfaces:**
- Consumes: không gì.
- Produces: `public static class LanguageDetector` với
  `public static string Detect(string? text, double threshold)` trả về đúng chuỗi `"vi"` hoặc
  `"en"`. Task 6 gọi hàm này.

- [ ] **Step 1: Viết test thất bại**

Tạo `tests/VirtualMicTts.Tests/LanguageDetectorTests.cs`:

```csharp
using VirtualMicTts.Tts;
using Xunit;

namespace VirtualMicTts.Tests;

public class LanguageDetectorTests
{
    private const double Threshold = 0.05;

    [Fact]
    public void Detect_CauVietCoDau_TraVeVi()
    {
        Assert.Equal("vi", LanguageDetector.Detect("Tôi cần đọc đoạn văn bản này.", Threshold));
    }

    [Fact]
    public void Detect_CauAnhThuan_TraVeEn()
    {
        Assert.Equal("en", LanguageDetector.Detect("Please read this sentence aloud.", Threshold));
    }

    [Fact]
    public void Detect_CauVietLanThuatNguAnh_TraVeVi()
    {
        // Đây là trường hợp trung tâm của spec §3.2: tỷ lệ dấu thấp nhưng khác 0 thì vẫn phải
        // chọn giọng Việt, vì giọng Anh đọc chữ Việt là hỏng không cứu được, còn giọng Việt đọc
        // chữ Anh thì Typeless nghe được.
        const string text = "Tôi cần deploy cái service này lên production trước sprint review.";

        Assert.Equal("vi", LanguageDetector.Detect(text, Threshold));
    }

    [Fact]
    public void Detect_ChiMotChuCoDauGiuaCauAnhDai_VanTraVeVi_NeuVuotNguong()
    {
        // "ở" phân rã thành o + horn + hook = 2 dấu trên 6 chữ cái = 33% > 5%.
        Assert.Equal("vi", LanguageDetector.Detect("mở code", Threshold));
    }

    [Fact]
    public void Detect_DGachNgangMotMinh_TinhLaTinHieuViet()
    {
        // đ/Đ là chữ riêng (U+0111/U+0110), không phân rã khi Normalize nên phải đếm tay.
        // Nếu quên đếm nó, "do dang" kiểu này sẽ bị nhận là tiếng Anh.
        Assert.Equal("vi", LanguageDetector.Detect("đang chay", Threshold));
    }

    [Fact]
    public void Detect_TyLeDungBangNguong_TraVeVi()
    {
        // 1 dấu / 20 chữ cái = 0,05 đúng bằng ngưỡng. Hợp đồng dùng >= nên phải ra "vi".
        Assert.Equal("vi", LanguageDetector.Detect("abcdefghijklmnopqrsà", 0.05));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345 67890 !!! ???")]
    [InlineData(null)]
    public void Detect_KhongCoChuCaiNao_TraVeEn_KhongNem(string? text)
    {
        // Không được chia cho 0. Trả "en" là lựa chọn an toàn: không có chữ thì đọc gì cũng như nhau.
        Assert.Equal("en", LanguageDetector.Detect(text, Threshold));
    }

    [Fact]
    public void Detect_NguongBang0_MoiVanBanCoChuCaiDeuLaVi()
    {
        Assert.Equal("vi", LanguageDetector.Detect("plain english", 0.0));
    }

    [Fact]
    public void Detect_NguongBang1_ChiVanBanToanDauMoiLaVi()
    {
        Assert.Equal("en", LanguageDetector.Detect("Tôi cần đọc", 1.0));
    }

    [Fact]
    public void Detect_ChuHoaCoDau_DemNhuChuThuong()
    {
        Assert.Equal("vi", LanguageDetector.Detect("TÔI CẦN ĐỌC", Threshold));
    }
}
```

- [ ] **Step 2: Chạy test để chắc nó thất bại**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo --filter "FullyQualifiedName~LanguageDetectorTests"
```

Kỳ vọng: FAIL khi biên dịch — `CS0103: The name 'LanguageDetector' does not exist`.

- [ ] **Step 3: Viết implementation nhỏ nhất**

Tạo `src/VirtualMicTts/Tts/LanguageDetector.cs`:

```csharp
using System.Globalization;
using System.Text;

namespace VirtualMicTts.Tts;

/// <summary>
/// Chọn giữa tiếng Việt và tiếng Anh bằng tỷ lệ chữ cái mang dấu riêng của tiếng Việt.
/// </summary>
/// <remarks>
/// Ngưỡng cố ý thấp và bất đối xứng, không phải luật đa số (spec §3.3). Vì hai chiều sai không
/// cân nhau: giọng Việt đọc từ tiếng Anh ra âm của người Việt nói tiếng Anh — bộ ASR nghe được;
/// còn giọng Anh đọc chữ Việt thì không có âm vị cho ô/ơ/ư/đ và thanh điệu, hỏng không cứu được.
/// Nên chỉ cần một lượng dấu đáng kể là đã đủ để chọn giọng Việt.
///
/// Giới hạn đã biết: tiếng Việt viết KHÔNG DẤU không có tín hiệu nào để nhận và sẽ ra "en".
/// Đã xác nhận với người dùng là không cần xử lý (spec §3.3).
/// </remarks>
public static class LanguageDetector
{
    /// <summary>Dấu tổ hợp Unicode — sau khi Normalize(FormD) thì dấu tiếng Việt nằm ở đây.</summary>
    private const char CombiningFirst = '\u0300';
    private const char CombiningLast = '\u036F';

    public static string Detect(string? text, double threshold)
    {
        if (string.IsNullOrEmpty(text)) return "en";

        var letters = 0;
        foreach (var c in text)
        {
            if (char.IsLetter(c)) letters++;
        }

        // Không có chữ cái nào (chuỗi rỗng, chỉ số, chỉ dấu câu) — không chia cho 0.
        if (letters == 0) return "en";

        var marked = 0;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            // đ/Đ là chữ riêng của bảng chữ cái tiếng Việt, KHÔNG phân rã thành d + dấu, nên
            // Normalize không sinh dấu tổ hợp cho nó. Phải đếm tay, nếu không "đang chay" sẽ
            // bị nhận là tiếng Anh.
            if (c is 'đ' or 'Đ') marked++;
            else if (c >= CombiningFirst && c <= CombiningLast) marked++;
        }

        return (double)marked / letters >= threshold ? "vi" : "en";
    }
}
```

- [ ] **Step 4: Chạy test để chắc nó pass**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo
```

Kỳ vọng: PASS. Tổng 122 + 13 = **135 test**.

- [ ] **Step 5: Commit**

```bash
git add src/VirtualMicTts/Tts/LanguageDetector.cs tests/VirtualMicTts.Tests/LanguageDetectorTests.cs
git commit -m "feat: LanguageDetector chon giong theo ty le dau tieng Viet

Ham thuan dung Normalize(FormD) dem dau to hop U+0300..U+036F cong so lan
xuat hien d-gach (U+0111/U+0110 la chu rieng, khong phan ra nen phai dem tay).

Nguong thap va bat doi xung theo spec muc 3.3, khong phai luat da so: giong Viet
doc tu Anh thi ASR nghe duoc, giong Anh doc chu Viet thi hong khong cuu duoc.

13 test gom ca duong bien: nguong 0, nguong 1, ty le dung bang nguong (dung
>=), chuoi rong/null/chi-so (khong chia cho 0), chu hoa co dau."
```

---

### Task 2: Nâng TFM lên `net8.0-windows10.0.19041.0`

Task riêng và nhỏ có chủ ý: nếu việc nâng TFM làm vỡ bất cứ thứ gì đang chạy, ta phát hiện ở
đây với 135 test làm lưới an toàn, chứ không lẫn vào lúc engine mới đang dở dang.

**Files:**
- Modify: `src/VirtualMicTts/VirtualMicTts.csproj:5`
- Modify: `tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj:4`

**Interfaces:**
- Consumes: không gì.
- Produces: TFM mới cho phép `using Windows.Media.SpeechSynthesis;` — Task 4 cần.

- [ ] **Step 1: Ghi lại mốc test hiện tại**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo
```

Kỳ vọng: PASS, 135 test. Ghi lại con số này để so sau khi nâng TFM.

- [ ] **Step 2: Đổi TFM ở csproj chính**

Trong `src/VirtualMicTts/VirtualMicTts.csproj`, đổi dòng 5:

```xml
    <TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>
```

- [ ] **Step 3: Đổi TFM ở csproj test**

Trong `tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj`, đổi dòng 4 thành y hệt:

```xml
    <TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>
```

Hai TFM **phải khớp nhau**, nếu không project test tham chiếu project exe sẽ lỗi
`NETSDK1005`/không tương thích framework.

- [ ] **Step 4: Chạy lại toàn bộ test — không được vỡ gì**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo
```

Kỳ vọng: PASS, vẫn **135 test**, 0 cảnh báo mới. Nếu có cảnh báo mới về phiên bản Windows SDK,
đọc kỹ — không được bỏ qua.

- [ ] **Step 5: Kiểm tra publish single-file vẫn chạy**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && taskkill //F //IM VirtualMicTts.exe 2>/dev/null; dotnet publish src/VirtualMicTts/VirtualMicTts.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish --nologo
```

Kỳ vọng: `Build succeeded`, sinh ra `publish/VirtualMicTts.exe`. Bước này quan trọng: nâng TFM
kéo theo các assembly WinRT projection, và đây là chỗ dễ vỡ nhất của single-file.

- [ ] **Step 6: Commit**

```bash
git add src/VirtualMicTts/VirtualMicTts.csproj tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj
git commit -m "chore: nang TFM len net8.0-windows10.0.19041.0 de mo WinRT

Buoc bat buoc truoc khi viet engine WinRT: System.Speech chi thay 12 giong
va khong co vi-VN, WinRT thay 31 giong gom vi-VN Microsoft An.

Task rieng va nho co chu dinh: neu nang TFM lam vo gi thi phat hien o day
voi 135 test lam luoi an toan, khong lan vao luc engine moi dang do dang.

Hai csproj phai cung TFM, neu khong project test tham chieu project exe se
loi khong tuong thich framework. Da kiem publish single-file van chay."
```

---

### Task 3: Map thang tốc độ

Hàm thuần, tách riêng để test được biên mà không cần dựng engine hay máy có giọng.

**Files:**
- Create: `src/VirtualMicTts/Tts/SpeakingRateMap.cs`
- Test: `tests/VirtualMicTts.Tests/SpeakingRateMapTests.cs`

**Interfaces:**
- Consumes: không gì.
- Produces: `public static class SpeakingRateMap` với
  `public static double ToSpeakingRate(int rate)` nhận `-10..10` (giá trị ngoài dải bị kẹp),
  trả `double` trong `0.5..3.0`. Task 4 gọi hàm này.

- [ ] **Step 1: Viết test thất bại**

Tạo `tests/VirtualMicTts.Tests/SpeakingRateMapTests.cs`:

```csharp
using VirtualMicTts.Tts;
using Xunit;

namespace VirtualMicTts.Tests;

public class SpeakingRateMapTests
{
    [Fact]
    public void ToSpeakingRate_0_TraVe1_TocDoBinhThuong()
    {
        Assert.Equal(1.0, SpeakingRateMap.ToSpeakingRate(0), 6);
    }

    [Fact]
    public void ToSpeakingRate_BienDuoi_TraVe05()
    {
        Assert.Equal(0.5, SpeakingRateMap.ToSpeakingRate(-10), 6);
    }

    [Fact]
    public void ToSpeakingRate_BienTren_TraVe30()
    {
        Assert.Equal(3.0, SpeakingRateMap.ToSpeakingRate(10), 6);
    }

    [Fact]
    public void ToSpeakingRate_NuaAm_ChiaDeuTu05Den1()
    {
        // Hai nửa có độ dốc khác nhau nên phải test riêng từng nửa, không chỉ hai đầu.
        Assert.Equal(0.75, SpeakingRateMap.ToSpeakingRate(-5), 6);
    }

    [Fact]
    public void ToSpeakingRate_NuaDuong_ChiaDeuTu1Den30()
    {
        Assert.Equal(2.0, SpeakingRateMap.ToSpeakingRate(5), 6);
    }

    [Theory]
    [InlineData(-999, 0.5)]
    [InlineData(999, 3.0)]
    [InlineData(-11, 0.5)]
    [InlineData(11, 3.0)]
    public void ToSpeakingRate_NgoaiDai_BiKep(int rate, double expected)
    {
        Assert.Equal(expected, SpeakingRateMap.ToSpeakingRate(rate), 6);
    }

    [Fact]
    public void ToSpeakingRate_LuonNamTrongDaiWinRtChoPhep()
    {
        // WinRT SpeakingRate chỉ nhận 0.5..6.0; ra ngoài là ArgumentException lúc chạy.
        for (var rate = -20; rate <= 20; rate++)
        {
            var result = SpeakingRateMap.ToSpeakingRate(rate);
            Assert.InRange(result, 0.5, 6.0);
        }
    }

    [Fact]
    public void ToSpeakingRate_TangDan_KhongGiamOBatKyDiemNao()
    {
        var previous = SpeakingRateMap.ToSpeakingRate(-10);
        for (var rate = -9; rate <= 10; rate++)
        {
            var current = SpeakingRateMap.ToSpeakingRate(rate);
            Assert.True(current > previous,
                $"rate={rate} cho {current} không lớn hơn giá trị trước {previous}");
            previous = current;
        }
    }
}
```

- [ ] **Step 2: Chạy test để chắc nó thất bại**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo --filter "FullyQualifiedName~SpeakingRateMapTests"
```

Kỳ vọng: FAIL khi biên dịch — `CS0103: The name 'SpeakingRateMap' does not exist`.

- [ ] **Step 3: Viết implementation nhỏ nhất**

Tạo `src/VirtualMicTts/Tts/SpeakingRateMap.cs`:

```csharp
namespace VirtualMicTts.Tts;

/// <summary>
/// Chuyển thang tốc độ của <see cref="ITtsEngine.SetRate"/> (-10..10, kiểu SAPI) sang
/// <c>SpeechSynthesizer.Options.SpeakingRate</c> của WinRT.
/// </summary>
/// <remarks>
/// WinRT cho phép 0.5..6.0, nhưng ở đây chỉ dùng tới 3.0. Lý do: audio này nuôi một bộ ASR
/// chứ không nuôi tai người, và đọc quá nhanh làm giảm độ chính xác phiên âm — nên phần trên
/// của dải mà API cho phép là giá trị không dùng được cho mục đích của app.
///
/// Hai nửa có độ dốc khác nhau vì 1.0 là điểm neo "tốc độ bình thường" và nó không nằm giữa
/// 0.5 và 3.0. Nửa âm trải 0.5..1.0, nửa dương trải 1.0..3.0.
/// </remarks>
public static class SpeakingRateMap
{
    private const double Normal = 1.0;
    private const double Slowest = 0.5;
    private const double Fastest = 3.0;

    public static double ToSpeakingRate(int rate)
    {
        var clamped = Math.Clamp(rate, -10, 10);

        return clamped <= 0
            ? Normal + clamped * ((Normal - Slowest) / 10.0)
            : Normal + clamped * ((Fastest - Normal) / 10.0);
    }
}
```

- [ ] **Step 4: Chạy test để chắc nó pass**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo
```

Kỳ vọng: PASS. Tổng 135 + 11 = **146 test**.

- [ ] **Step 5: Commit**

```bash
git add src/VirtualMicTts/Tts/SpeakingRateMap.cs tests/VirtualMicTts.Tests/SpeakingRateMapTests.cs
git commit -m "feat: map thang toc do -10..10 sang SpeakingRate cua WinRT

Dich la 0.5..3.0 chu khong phai 0.5..6.0 nhu spec ghi. Ly do: spec ghi dai
ma API cho phep, con audio nay nuoi mot bo ASR chu khong nuoi tai nguoi --
doc qua nhanh lam giam do chinh xac phien am, nen phan tren cua dai la gia
tri khong dung duoc cho muc dich cua app. Task 9 cap nhat spec cho khop.

Hai nua co do doc khac nhau vi 1.0 la diem neo 'binh thuong' va no khong
nam giua 0.5 va 3.0, nen test rieng tung nua chu khong chi hai dau.

11 test gom: bat bien luon nam trong dai WinRT cho phep voi moi rate tu -20
den 20, va bat bien don dieu tang (khong giam o bat ky diem nao)."
```

---

### Task 4: `WinRtTtsEngine` — engine mới, chưa có tự chọn giọng

Chỉ thay engine, giữ y nguyên hành vi hiện tại. Tự chọn giọng để sang Task 6, để nếu engine mới
có vấn đề thì ta biết đó là vấn đề của engine chứ không phải của việc chọn giọng.

**Files:**
- Create: `src/VirtualMicTts/Tts/WinRtTtsEngine.cs`
- Test: `tests/VirtualMicTts.Tests/WinRtTtsEngineTests.cs`

**Interfaces:**
- Consumes: `SpeakingRateMap.ToSpeakingRate(int) -> double` (Task 3);
  `TtsVoice(string Name, string Culture)`, `SynthesizedAudio(byte[] Pcm, WaveFormat Format)`,
  `ITtsEngine` (đã có trong `src/VirtualMicTts/Tts/ITtsEngine.cs`).
- Produces: `public sealed class WinRtTtsEngine : ITtsEngine` với constructor không tham số.
  Task 6 thêm phương thức vào lớp này; Task 7 dựng nó trong `Program.cs`.

- [ ] **Step 1: Viết test thất bại**

Tạo `tests/VirtualMicTts.Tests/WinRtTtsEngineTests.cs`:

```csharp
using VirtualMicTts.Tts;
using Xunit;

namespace VirtualMicTts.Tests;

/// <summary>
/// Chạy WinRT thật trên máy thật, cùng kiểu với SapiTtsEngineTests trước đây. Yêu cầu máy có
/// ít nhất một giọng en. Test nào cần giọng vi-VN thì tự bỏ qua khi máy chưa cài gói đó, thay
/// vì làm đỏ cả bộ test trên máy khác.
/// </summary>
public class WinRtTtsEngineTests
{
    private static bool HasVietnamese(ITtsEngine engine) =>
        engine.GetVoices().Any(v => v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void GetVoices_ThayNhieuGiongHonSapi()
    {
        using var engine = new WinRtTtsEngine();

        var voices = engine.GetVoices();

        // Đây là cả lý do tồn tại của engine này: SAPI thấy 12 giọng trên máy đích, WinRT thấy 31.
        Assert.True(voices.Count > 12,
            $"WinRT phải thấy nhiều giọng hơn SAPI, chỉ thấy {voices.Count}");
        Assert.Contains(voices, v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GetVoices_MoiGiongDeuCoTenVaCulture()
    {
        using var engine = new WinRtTtsEngine();

        foreach (var voice in engine.GetVoices())
        {
            Assert.False(string.IsNullOrWhiteSpace(voice.Name));
            Assert.False(string.IsNullOrWhiteSpace(voice.Culture));
        }
    }

    [Fact]
    public void GetVoices_ThayGiongVietNeuDaCaiGoi()
    {
        using var engine = new WinRtTtsEngine();

        if (!HasVietnamese(engine)) return;   // máy chưa cài gói vi-VN

        Assert.Contains(engine.GetVoices(),
            v => v.Name.Contains("An", StringComparison.OrdinalIgnoreCase) &&
                 v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SelectVoice_TenKhongTonTai_FallbackSangGiongEn_KhongNem()
    {
        using var engine = new WinRtTtsEngine();

        engine.SelectVoice("Giong Khong Ton Tai 12345");

        Assert.NotNull(engine.SelectedVoice);
        Assert.StartsWith("en", engine.SelectedVoice!.Culture, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SelectVoice_TenTonTai_ChonDungGiongDo()
    {
        using var engine = new WinRtTtsEngine();
        var target = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(target.Name);

        Assert.Equal(target, engine.SelectedVoice);
    }

    [Fact]
    public async Task SynthesizeAsync_TraVePcm16BitCoDuLieu()
    {
        using var engine = new WinRtTtsEngine();
        engine.SelectVoice(null);

        var audio = await engine.SynthesizeAsync("Hello world, this is a test.", CancellationToken.None);

        Assert.True(audio.Pcm.Length > 0, "PCM phải có dữ liệu");
        Assert.Equal(16, audio.Format.BitsPerSample);
        Assert.True(audio.Format.SampleRate > 0);
        Assert.True(audio.Format.Channels >= 1);
    }

    [Fact]
    public async Task SynthesizeAsync_DocDinhDangTuHeaderChuKhongDoanCung()
    {
        // Spec §3.1: phải đọc header WAV thay vì giả định 16 kHz. Đo thực cho 16000 Hz mono,
        // nhưng test khẳng định định dạng ĐỌC ĐƯỢC và nhất quán, không khẳng định con số cứng.
        using var engine = new WinRtTtsEngine();
        engine.SelectVoice(null);

        var audio = await engine.SynthesizeAsync("Testing the wave header.", CancellationToken.None);

        var bytesPerSample = audio.Format.BitsPerSample / 8 * audio.Format.Channels;
        Assert.True(audio.Pcm.Length % bytesPerSample == 0,
            "độ dài PCM phải là bội số của kích thước một frame — nếu không thì header đọc sai");
    }

    [Fact]
    public async Task SynthesizeAsync_GiongViet_DocDuocVanBanLanVietAnh()
    {
        using var engine = new WinRtTtsEngine();
        if (!HasVietnamese(engine)) return;

        var vi = engine.GetVoices()
            .First(v => v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
        engine.SelectVoice(vi.Name);

        var audio = await engine.SynthesizeAsync(
            "Tôi cần deploy cái service này lên production.", CancellationToken.None);

        Assert.True(audio.Pcm.Length > 0);
        Assert.Equal(vi, engine.SelectedVoice);
    }

    [Fact]
    public async Task SynthesizeAsync_TokenDaHuy_NemOperationCanceled()
    {
        using var engine = new WinRtTtsEngine();
        engine.SelectVoice(null);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => engine.SynthesizeAsync("Hello", cts.Token));
    }

    [Fact]
    public async Task SynthesizeAsync_GoiNhieuLanLienTiep_KhongLoi()
    {
        using var engine = new WinRtTtsEngine();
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
        using var engine = new WinRtTtsEngine();
        engine.SelectVoice(null);
        const string text = "This is a reasonably long sentence used to compare speaking rates.";

        engine.SetRate(0);
        var normal = await engine.SynthesizeAsync(text, CancellationToken.None);

        engine.SetRate(8);
        var fast = await engine.SynthesizeAsync(text, CancellationToken.None);

        Assert.True(fast.Pcm.Length < normal.Pcm.Length,
            $"rate=8 cho {fast.Pcm.Length} byte, không ít hơn rate=0 cho {normal.Pcm.Length} byte");
    }

    [Fact]
    public async Task SynthesizeAsync_SauKhiDispose_NemObjectDisposed()
    {
        var engine = new WinRtTtsEngine();
        engine.SelectVoice(null);
        engine.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => engine.SynthesizeAsync("Hello", CancellationToken.None));
    }
}
```

- [ ] **Step 2: Chạy test để chắc nó thất bại**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo --filter "FullyQualifiedName~WinRtTtsEngineTests"
```

Kỳ vọng: FAIL khi biên dịch — `CS0246: The type or namespace name 'WinRtTtsEngine' could not be found`.

- [ ] **Step 3: Viết implementation nhỏ nhất**

Tạo `src/VirtualMicTts/Tts/WinRtTtsEngine.cs`:

```csharp
using NAudio.Wave;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace VirtualMicTts.Tts;

/// <summary>
/// TTS qua WinRT <c>Windows.Media.SpeechSynthesis</c>. Thay cho <c>SapiTtsEngine</c> vì
/// <c>System.Speech</c> chỉ thấy giọng đăng ký ở <c>HKLM\SOFTWARE\Microsoft\Speech\Voices</c>,
/// còn gói ngôn ngữ cài thêm — gồm vi-VN — chỉ đăng ký vào <c>Speech_OneCore\Voices</c>.
/// Đo trên máy đích: SAPI thấy 12 giọng, WinRT thấy 31.
/// </summary>
/// <remarks>
/// <c>SpeechSynthesizer</c> của WinRT cũng không thread-safe và <c>SynthesizeAsync</c> vẫn bị
/// gọi từ thread pool, nên giữ nguyên semaphore tuần tự hoá như engine cũ.
/// </remarks>
public sealed class WinRtTtsEngine : ITtsEngine
{
    private readonly SpeechSynthesizer _synth = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public TtsVoice? SelectedVoice { get; private set; }

    public IReadOnlyList<TtsVoice> GetVoices() =>
        SpeechSynthesizer.AllVoices
            .Select(v => new TtsVoice(v.DisplayName, v.Language))
            .ToList();

    public void SelectVoice(string? voiceName)
    {
        var picked = PickVoice(voiceName);
        _synth.Voice = picked.Info;
        SelectedVoice = picked.Voice;
    }

    public void SetRate(int rate) => _synth.Options.SpeakingRate = SpeakingRateMap.ToSpeakingRate(rate);

    public void SetVolume(int volume) => _synth.Options.AudioVolume = Math.Clamp(volume, 0, 100) / 100.0;

    public async Task<SynthesizedAudio> SynthesizeAsync(string text, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();

            using var speech = await _synth.SynthesizeTextToStreamAsync(text).AsTask(ct)
                                           .ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();

            // Đọc bằng DataReader thuần WinRT thay vì AsStreamForRead(): tránh phụ thuộc vào
            // extension method mà tuỳ phiên bản CsWinRT có thể không nạp được. Cách này đã
            // được kiểm chứng bằng script spike trước khi viết engine.
            var size = (uint)speech.Size;
            using var reader = new DataReader(speech.GetInputStreamAt(0));
            await reader.LoadAsync(size).AsTask(ct).ConfigureAwait(false);
            var wav = new byte[size];
            reader.ReadBytes(wav);

            ct.ThrowIfCancellationRequested();

            // Đọc định dạng từ header thay vì giả định 16 kHz mono (spec §3.1): giọng khác nhau
            // có thể ra sample rate khác nhau, và đoán sai thì phát nhiễu vào cable.
            using var wavStream = new MemoryStream(wav, writable: false);
            using var wavReader = new WaveFileReader(wavStream);
            var format = wavReader.WaveFormat;
            using var pcm = new MemoryStream();
            wavReader.CopyTo(pcm);

            return new SynthesizedAudio(pcm.ToArray(), format);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Tìm giọng theo tên, lùi về giọng en đầu tiên, rồi lùi về giọng bất kỳ. Trả về cả đối
    /// tượng WinRT (để gán) và bản ghi của ta (để phơi ra ngoài).
    /// </summary>
    private static (VoiceInformation Info, TtsVoice Voice) PickVoice(string? voiceName)
    {
        var all = SpeechSynthesizer.AllVoices;
        if (all.Count == 0)
            throw new InvalidOperationException("Máy không có giọng TTS nào khả dụng.");

        var info =
            all.FirstOrDefault(v => string.Equals(v.DisplayName, voiceName,
                                                  StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(v => v.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            ?? all[0];

        return (info, new TtsVoice(info.DisplayName, info.Language));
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

- [ ] **Step 4: Chạy test để chắc nó pass**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo
```

Kỳ vọng: PASS. Tổng 146 + 12 = **158 test**.

Nếu `SynthesizeAsync_SauKhiDispose_NemObjectDisposed` thất bại vì ném
`ObjectDisposedException` từ `_gate` thay vì từ chỗ ta kiểm — vẫn đúng loại exception, test pass.
Nếu ném loại khác, kiểm lại thứ tự: `ObjectDisposedException.ThrowIf` phải là dòng đầu tiên.

- [ ] **Step 5: Commit**

```bash
git add src/VirtualMicTts/Tts/WinRtTtsEngine.cs tests/VirtualMicTts.Tests/WinRtTtsEngineTests.cs
git commit -m "feat: WinRtTtsEngine thay SapiTtsEngine de dung duoc giong vi-VN

System.Speech chi thay giong dang ky o Speech\\Voices, con goi ngon ngu cai
them -- gom vi-VN -- chi dang ky vao Speech_OneCore\\Voices. Do tren may dich:
SAPI thay 12 giong, WinRT thay 31.

Doc stream bang DataReader thuan WinRT thay vi AsStreamForRead() de tranh phu
thuoc vao extension method ma tuy phien ban CsWinRT co the khong nap duoc --
cach nay da kiem chung bang script spike truoc khi viet engine.

Doc dinh dang tu header WAV thay vi gia dinh 16 kHz mono: giong khac nhau co
the ra sample rate khac nhau, doan sai thi phat nhieu vao cable.

Giu semaphore tuan tu hoa: SpeechSynthesizer cua WinRT cung khong thread-safe.

Chua co tu chon giong -- de sang task sau, de neu engine moi co van de thi
biet do la van de cua engine chu khong phai cua viec chon giong.

12 test chay WinRT that. Test can giong vi-VN tu bo qua khi may chua cai goi,
thay vi lam do ca bo test tren may khac."
```

---

### Task 5: Cấu hình cho tự chọn giọng

**Files:**
- Modify: `src/VirtualMicTts/Config/AppSettings.cs:9` (record `TtsSettings`), `:34` (dòng `Tts` trong `Defaults`)
- Modify: `src/VirtualMicTts/Config/SettingsLoader.cs:69-72` (dựng `TtsSettings`), `:146-151` (`TtsDto`)
- Modify: `src/VirtualMicTts/Config/SettingsFile.cs:16-20` (khối `tts` trong `DefaultJson`)
- Test: `tests/VirtualMicTts.Tests/SettingsLoaderTests.cs` (thêm vào file đã có)

**Interfaces:**
- Consumes: không gì.
- Produces: `TtsSettings(string Voice, int Rate, int Volume, bool AutoVoice,
  string VoiceVi, string VoiceEn, double VietnameseThreshold)`.
  Task 6 và Task 7 đọc bốn trường mới này.

**Sai lệch có chủ ý so với spec §6:** spec ghi `voiceByLanguage` là một từ điển
`IReadOnlyDictionary<string, string>` trong `TtsSettings`. Kế hoạch dùng **hai trường string**
`VoiceVi`/`VoiceEn` thay vào, còn **hình dạng JSON giữ đúng như spec** (`voiceByLanguage` vẫn là
object có khoá `vi`/`en`). Hai lý do:

1. `AppSettings` là `record`, và 5 test đang có so sánh nguyên khối
   `Assert.Equal(AppSettings.Defaults, result.Settings)` (dòng 65, 75, 164, 176, 196 của
   `SettingsLoaderTests.cs`). Record so sánh `IReadOnlyDictionary` bằng **tham chiếu**, nên mỗi
   lần `Load` dựng từ điển mới là cả 5 test đỏ. Cách chữa duy nhất mà vẫn giữ từ điển là làm yếu
   5 test đó xuống so từng trường — đắt hơn nhiều so với đổi kiểu, và để lại cái bẫy cho mọi
   test viết sau.
2. Từ điển là tính tổng quát giả: `LanguageDetector.Detect` chỉ trả về được `"vi"` hoặc `"en"`,
   nên không có khoá thứ ba nào có thể được tra tới. Cần ngôn ngữ thứ ba thì phải sửa detector
   trước, và lúc đó thêm một trường là việc nhỏ nhất trong đợt đó.

- [ ] **Step 1: Viết test thất bại**

Thêm vào cuối class trong `tests/VirtualMicTts.Tests/SettingsLoaderTests.cs`:

```csharp
    // ---- Tự chọn giọng theo ngôn ngữ -------------------------------------

    [Fact]
    public void Load_MacDinh_AutoVoiceBat()
    {
        var result = SettingsLoader.Load(null);

        Assert.True(result.Settings.Tts.AutoVoice);
    }

    [Fact]
    public void Load_MacDinh_CoGiongChoCaViVaEn()
    {
        var result = SettingsLoader.Load(null);

        Assert.Equal("Microsoft An", result.Settings.Tts.VoiceVi);
        Assert.Equal("Microsoft Zira Desktop", result.Settings.Tts.VoiceEn);
    }

    [Fact]
    public void Load_MacDinh_NguongLa005()
    {
        var result = SettingsLoader.Load(null);

        Assert.Equal(0.05, result.Settings.Tts.VietnameseThreshold, 6);
    }

    // Không thêm test riêng cho DefaultJson: test `DefaultJson_ParseRaDungGiaTriMacDinh` đã có
    // (dòng ~158) so nguyên khối `Assert.Equal(AppSettings.Defaults, result.Settings)`, và nhờ
    // VoiceVi/VoiceEn là string nên nó tự phủ luôn bốn trường mới. Đó chính là lý do chọn hai
    // string thay vì từ điển — nếu test cũ đó đỏ sau Step 3, kiểu đã chọn sai.

    [Fact]
    public void Load_AutoVoiceTat_DocDungGiaTri()
    {
        var result = SettingsLoader.Load("""{ "tts": { "autoVoice": false } }""");

        Assert.False(result.Settings.Tts.AutoVoice);
    }

    [Fact]
    public void Load_GhiDeGiongChoMotNgonNgu_GiuNguyenNgonNguConLai()
    {
        var result = SettingsLoader.Load(
            """{ "tts": { "voiceByLanguage": { "vi": "Giong Viet Khac" } } }""");

        Assert.Equal("Giong Viet Khac", result.Settings.Tts.VoiceVi);
        // Khoá thiếu phải lùi về mặc định, không bị mất.
        Assert.Equal("Microsoft Zira Desktop", result.Settings.Tts.VoiceEn);
    }

    [Fact]
    public void Load_GiongDeTrong_LuiVeMacDinh_KhongThanhChuoiRong()
    {
        // Chuỗi rỗng sẽ làm engine không tra được giọng nào và lùi âm thầm. Coi như không ghi.
        var result = SettingsLoader.Load(
            """{ "tts": { "voiceByLanguage": { "vi": "  " } } }""");

        Assert.Equal("Microsoft An", result.Settings.Tts.VoiceVi);
    }

    [Fact]
    public void Load_KhongCoKhoiVoiceByLanguage_DungCaHaiMacDinh()
    {
        var result = SettingsLoader.Load("""{ "tts": { "rate": 3 } }""");

        Assert.Equal("Microsoft An", result.Settings.Tts.VoiceVi);
        Assert.Equal("Microsoft Zira Desktop", result.Settings.Tts.VoiceEn);
    }

    [Theory]
    [InlineData(-0.5, 0.0)]
    [InlineData(1.5, 1.0)]
    public void Load_NguongNgoaiDai_BiKepVaCanhBao(double given, double expected)
    {
        var result = SettingsLoader.Load(
            $$"""{ "tts": { "vietnameseThreshold": {{given.ToString(System.Globalization.CultureInfo.InvariantCulture)}} } }""");

        Assert.Equal(expected, result.Settings.Tts.VietnameseThreshold, 6);
        Assert.Contains(result.Warnings, w => w.Contains("vietnameseThreshold"));
    }

    [Fact]
    public void Load_NguongTrongDai_KhongCanhBao()
    {
        var result = SettingsLoader.Load("""{ "tts": { "vietnameseThreshold": 0.2 } }""");

        Assert.Equal(0.2, result.Settings.Tts.VietnameseThreshold, 6);
        Assert.DoesNotContain(result.Warnings, w => w.Contains("vietnameseThreshold"));
    }
```

- [ ] **Step 2: Chạy test để chắc nó thất bại**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo --filter "FullyQualifiedName~SettingsLoaderTests"
```

Kỳ vọng: FAIL khi biên dịch — `CS1061: 'TtsSettings' does not contain a definition for 'AutoVoice'`.

- [ ] **Step 3a: Mở rộng `TtsSettings` và `Defaults`**

Trong `src/VirtualMicTts/Config/AppSettings.cs`, thay dòng 9:

```csharp
/// <param name="Voice">Giọng dùng khi <paramref name="AutoVoice"/> tắt, và là đường lùi chung.</param>
/// <param name="AutoVoice">Bật thì chọn giọng theo ngôn ngữ chủ đạo của từng đoạn text.</param>
/// <param name="VoiceVi">Giọng đọc tiếng Việt. JSON: <c>tts.voiceByLanguage.vi</c>.</param>
/// <param name="VoiceEn">Giọng đọc tiếng Anh. JSON: <c>tts.voiceByLanguage.en</c>.</param>
/// <param name="VietnameseThreshold">Tỷ lệ chữ cái có dấu tiếng Việt để coi là tiếng Việt.</param>
/// <remarks>
/// Hai trường string chứ không phải một từ điển, dù JSON vẫn là object có khoá. Vì
/// <see cref="AppSettings"/> là record và record so sánh <c>IReadOnlyDictionary</c> bằng THAM
/// CHIẾU — mỗi lần <c>Load</c> dựng từ điển mới thì mọi test so sánh nguyên khối
/// <c>Assert.Equal(AppSettings.Defaults, ...)</c> sẽ đỏ. Và từ điển ở đây là tính tổng quát giả:
/// <c>LanguageDetector</c> chỉ trả về được "vi" hoặc "en", nên không có khoá thứ ba nào tra tới.
/// </remarks>
public sealed record TtsSettings(
    string Voice,
    int Rate,
    int Volume,
    bool AutoVoice,
    string VoiceVi,
    string VoiceEn,
    double VietnameseThreshold);
```

Và thay dòng 34 (`new TtsSettings("Microsoft Zira Desktop", 0, 100),`) trong `Defaults`:

```csharp
        new TtsSettings("Microsoft Zira Desktop", 0, 100,
                        AutoVoice: true,
                        VoiceVi: "Microsoft An",
                        VoiceEn: "Microsoft Zira Desktop",
                        VietnameseThreshold: 0.05),
```

- [ ] **Step 3b: Đọc ba trường mới trong `SettingsLoader`**

Trong `src/VirtualMicTts/Config/SettingsLoader.cs`, thay khối dựng `TtsSettings` (dòng 69-72):

```csharp
            new TtsSettings(
                dto.Tts?.Voice ?? defaults.Tts.Voice,
                ClampInt(dto.Tts?.Rate, defaults.Tts.Rate, -10, 10, "tts.rate", warnings),
                ClampInt(dto.Tts?.Volume, defaults.Tts.Volume, 0, 100, "tts.volume", warnings),
                dto.Tts?.AutoVoice ?? defaults.Tts.AutoVoice,
                NonBlank(dto.Tts?.VoiceByLanguage?.Vi, defaults.Tts.VoiceVi),
                NonBlank(dto.Tts?.VoiceByLanguage?.En, defaults.Tts.VoiceEn),
                ClampDouble(dto.Tts?.VietnameseThreshold, defaults.Tts.VietnameseThreshold,
                            0.0, 1.0, "tts.vietnameseThreshold", warnings)),
```

Thêm hai hàm trợ giúp ngay dưới `ClampFloat`:

```csharp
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
```

Và mở rộng `TtsDto` (dòng 146-151), thêm một DTO lồng cho khối `voiceByLanguage`. Giữ hình dạng
JSON gom nhóm như spec §6, dù bên trong `AppSettings` là hai trường phẳng:

```csharp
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
```

- [ ] **Step 3c: Cập nhật `DefaultJson`**

Trong `src/VirtualMicTts/Config/SettingsFile.cs`, thay khối `"tts"` (dòng 16-20):

```
      "tts": {
        "voice": "Microsoft Zira Desktop",
        "autoVoice": true,
        "voiceByLanguage": {
          "vi": "Microsoft An",
          "en": "Microsoft Zira Desktop"
        },
        "vietnameseThreshold": 0.05,
        "rate": 0,
        "volume": 100
      },
```

- [ ] **Step 4: Chạy test để chắc nó pass**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo
```

Kỳ vọng: PASS. Tổng 158 + 10 = **168 test** (9 phương pháp test, trong đó một `[Theory]` có 2 `[InlineData]` nên xUnit đếm 10 ca).

Hai điều phải kiểm ở bước này, không được bỏ qua:
- Test cũ `DefaultJson_ParseRaDungGiaTriMacDinh` (dòng ~158) phải **vẫn xanh không sửa gì**. Nó
  so nguyên khối `Assert.Equal(AppSettings.Defaults, result.Settings)`, nên nó chính là phép thử
  cho quyết định dùng hai string thay vì từ điển. Nếu nó đỏ, `DefaultJson` ở Step 3c lệch với
  `Defaults` ở Step 3a — sửa cho khớp, **đừng** làm yếu test.
- Bốn test cũ khác cũng so nguyên khối (dòng 65, 75, 164, 176, 196) phải xanh không sửa gì.

Test cũ nào vỡ vì `TtsSettings` đổi số tham số thì sửa chỗ gọi — **không** đổi chữ ký ngược lại.

- [ ] **Step 5: Commit**

```bash
git add src/VirtualMicTts/Config/ tests/VirtualMicTts.Tests/SettingsLoaderTests.cs
git commit -m "feat: cau hinh tts.autoVoice, voiceByLanguage, vietnameseThreshold

Luu thanh hai truong string VoiceVi/VoiceEn chu khong phai mot tu dien, du
hinh dang JSON van la object co khoa vi/en nhu spec muc 6 ghi. Ly do: AppSettings
la record va record so sanh IReadOnlyDictionary bang THAM CHIEU, nen moi lan
Load dung tu dien moi thi 5 test so sanh nguyen khoi Assert.Equal(Defaults,..)
se do. Cach chua duy nhat ma van giu tu dien la lam yeu 5 test do xuong so
tung truong -- dat hon nhieu so voi doi kieu, va de lai cai bay cho moi test
viet sau. Ngoai ra tu dien la tinh tong quat gia: LanguageDetector chi tra ve
duoc 'vi' hoac 'en' nen khong co khoa thu ba nao tra toi duoc.

Gia tri rong/trang coi nhu khong ghi: neu nhan nguyen, engine se khong tra
duoc giong nao va lui am tham.

9 phuong phap test moi (10 ca). Quan trong hon: test cu DefaultJson_ParseRaDungGiaTriMacDinh van
xanh khong sua gi -- do la phep thu cho quyet dinh kieu o tren."
```

---

### Task 6: Tự chọn giọng trong engine

**Files:**
- Modify: `src/VirtualMicTts/Tts/ITtsEngine.cs` (thêm một thành viên)
- Modify: `src/VirtualMicTts/Tts/WinRtTtsEngine.cs` (hiện thực)
- Modify: `tests/VirtualMicTts.Tests/Fakes/SpeechQueueFakes.cs` (`FakeTtsEngine` phải có thành viên mới)
- Modify: `src/VirtualMicTts/Tts/SapiTtsEngine.cs` (no-op tạm, Task 7 xoá cả file)
- Test: `tests/VirtualMicTts.Tests/WinRtTtsEngineTests.cs` (thêm vào file đã có)

**Interfaces:**
- Consumes: `LanguageDetector.Detect(string?, double) -> string` (Task 1). KHÔNG đọc
  `AppSettings` — ngưỡng và tên giọng vào qua tham số, để tầng TTS không phụ thuộc tầng cấu hình.
  (`TtsSettings` là thứ Task 7 đọc rồi truyền vào, không phải Task 6.)
- Produces: `void ConfigureAutoVoice(bool enabled, string voiceVi, string voiceEn, double vietnameseThreshold)`
  trên `ITtsEngine`. Task 7 gọi nó từ `Program.cs`.

**Ghi chú thiết kế:** logic này đặt trong engine chứ không trong `SpeechQueue`, dù `SpeechQueue`
đã có sẵn `Func<AppSettings>` và làm ở đó thì khỏi đổi interface. Lý do: `SpeechQueue` là file
giữ cả bốn bất biến an toàn BB-1..BB-4 với 25 test quanh nó. Giữ nó đóng băng đáng giá hơn là
tiết kiệm một thành viên interface.

- [ ] **Step 1: Viết test thất bại**

Thêm vào cuối class trong `tests/VirtualMicTts.Tests/WinRtTtsEngineTests.cs`:

```csharp
    // ---- Tự chọn giọng theo ngôn ngữ -------------------------------------

    private const string NoVoice = "";

    [Fact]
    public async Task AutoVoice_VanBanViet_ChonGiongViet()
    {
        using var engine = new WinRtTtsEngine();
        if (!HasVietnamese(engine)) return;

        var vi = engine.GetVoices()
            .First(v => v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
        var en = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(true, vi.Name, en.Name, 0.05);

        await engine.SynthesizeAsync("Tôi cần đọc đoạn văn bản này.", CancellationToken.None);

        Assert.Equal(vi.Name, engine.LastUsedVoiceName);
    }

    [Fact]
    public async Task AutoVoice_VanBanAnh_ChonGiongAnh()
    {
        using var engine = new WinRtTtsEngine();
        if (!HasVietnamese(engine)) return;

        var vi = engine.GetVoices()
            .First(v => v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
        var en = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(vi.Name);
        engine.ConfigureAutoVoice(true, vi.Name, en.Name, 0.05);

        await engine.SynthesizeAsync("Please read this sentence aloud.", CancellationToken.None);

        Assert.Equal(en.Name, engine.LastUsedVoiceName);
    }

    [Fact]
    public async Task AutoVoice_Tat_LuonDungGiongDaChonTay()
    {
        using var engine = new WinRtTtsEngine();
        var voices = engine.GetVoices();
        var en = voices.First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        // Giọng khác hẳn để chứng minh cờ tắt thực sự thắng, chứ không phải hai đường cùng
        // dẫn về một kết quả rồi test pass vì trùng hợp.
        var other = voices.First(v => v.Name != en.Name);

        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(false, other.Name, other.Name, 0.05);

        await engine.SynthesizeAsync("Tôi cần đọc đoạn văn bản này.", CancellationToken.None);

        Assert.Equal(en.Name, engine.LastUsedVoiceName);
    }

    [Fact]
    public async Task AutoVoice_GiongCauHinhKhongTonTai_LuiVeGiongDaChon_KhongNem()
    {
        using var engine = new WinRtTtsEngine();
        var en = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(true, "Giong Khong Ton Tai 12345", en.Name, 0.05);

        // Không được ném: người dùng chưa cài gói vi-VN vẫn phải đọc được, chỉ là bằng giọng lùi.
        var audio = await engine.SynthesizeAsync("Tôi cần đọc.", CancellationToken.None);

        Assert.True(audio.Pcm.Length > 0);
        Assert.Equal(en.Name, engine.LastUsedVoiceName);
    }

    [Fact]
    public async Task AutoVoice_ChuaCauHinhGiongNao_LuiVeGiongDaChon()
    {
        using var engine = new WinRtTtsEngine();
        var en = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(true, NoVoice, NoVoice, 0.05);

        await engine.SynthesizeAsync("Tôi cần đọc đoạn văn bản này.", CancellationToken.None);

        Assert.Equal(en.Name, engine.LastUsedVoiceName);
    }

    [Fact]
    public async Task AutoVoice_KhongDoiSelectedVoice()
    {
        // SelectedVoice giữ nghĩa "giọng đã cấu hình/chọn tay". Program.cs dùng nó cho cảnh báo
        // lúc khởi động và TrayApp dùng cho dấu tick — nếu tự chọn giọng làm nó nhảy theo từng
        // câu thì cả hai chỗ đó nói sai.
        using var engine = new WinRtTtsEngine();
        if (!HasVietnamese(engine)) return;

        var vi = engine.GetVoices()
            .First(v => v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
        var en = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(true, vi.Name, en.Name, 0.05);

        await engine.SynthesizeAsync("Tôi cần đọc đoạn văn bản này.", CancellationToken.None);

        Assert.Equal(en.Name, engine.SelectedVoice!.Name);
    }
```

- [ ] **Step 2: Chạy test để chắc nó thất bại**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo --filter "FullyQualifiedName~WinRtTtsEngineTests"
```

Kỳ vọng: FAIL khi biên dịch — `CS1061: 'WinRtTtsEngine' does not contain a definition for 'ConfigureAutoVoice'`.

- [ ] **Step 3a: Thêm thành viên vào `ITtsEngine`**

Trong `src/VirtualMicTts/Tts/ITtsEngine.cs`, thêm vào interface, ngay trên `SynthesizeAsync`:

```csharp
    /// <summary>
    /// Cấu hình việc tự chọn giọng theo ngôn ngữ chủ đạo của text.
    /// </summary>
    /// <remarks>
    /// Đặt ở tầng engine chứ không ở <c>SpeechQueue</c> dù chỗ đó đã có sẵn cấu hình: giữ
    /// <c>SpeechQueue</c> đóng băng đáng giá hơn, vì nó là file mang cả bốn bất biến an toàn.
    /// Ngưỡng truyền vào đây thay vì để engine đọc <c>AppSettings</c>, để tầng TTS không phụ
    /// thuộc tầng cấu hình.
    /// </remarks>
    void ConfigureAutoVoice(bool enabled,
                            string voiceVi, string voiceEn,
                            double vietnameseThreshold);
```

- [ ] **Step 3b: Hiện thực trong `WinRtTtsEngine`**

Trong `src/VirtualMicTts/Tts/WinRtTtsEngine.cs`, thêm ba field cạnh các field đã có:

```csharp
    private bool _autoVoice;
    private string _voiceVi = "";
    private string _voiceEn = "";
    private double _vietnameseThreshold = 0.05;
```

Thêm thuộc tính công khai ngay dưới `SelectedVoice`:

```csharp
    /// <summary>
    /// Tên giọng thực sự dùng ở lần tổng hợp gần nhất. Khác <see cref="SelectedVoice"/> khi
    /// tự chọn giọng đang bật. Phơi ra để test kiểm được, và để chẩn đoán khi đọc sai giọng.
    /// </summary>
    public string? LastUsedVoiceName { get; private set; }
```

Thêm phương thức:

```csharp
    public void ConfigureAutoVoice(bool enabled,
                                   string voiceVi, string voiceEn,
                                   double vietnameseThreshold)
    {
        _autoVoice = enabled;
        _voiceVi = voiceVi;
        _voiceEn = voiceEn;
        _vietnameseThreshold = vietnameseThreshold;
    }
```

Trong `SynthesizeAsync`, ngay sau `ct.ThrowIfCancellationRequested();` đầu tiên bên trong khối
`try` (sau khi đã lấy semaphore), thêm:

```csharp
            ApplyAutoVoice(text);
```

Và thêm phương thức riêng:

```csharp
    /// <summary>
    /// Đặt giọng theo ngôn ngữ chủ đạo của <paramref name="text"/>. Không đổi
    /// <see cref="SelectedVoice"/> — thuộc tính đó giữ nghĩa "giọng đã cấu hình/chọn tay", và
    /// cả cảnh báo lúc khởi động lẫn dấu tick trên tray đều dựa vào nó.
    /// </summary>
    private void ApplyAutoVoice(string text)
    {
        // Gọi trong vùng semaphore, ngay trước khi tổng hợp: gán Voice giữa lúc đang tổng hợp
        // là đúng cái race mà việc khóa menu Giọng lúc đang đọc đã cố tránh.
        if (!_autoVoice)
        {
            LastUsedVoiceName = SelectedVoice?.Name;
            return;
        }

        var wanted = LanguageDetector.Detect(text, _vietnameseThreshold) == "vi" ? _voiceVi : _voiceEn;

        if (!string.IsNullOrWhiteSpace(wanted))
        {
            var match = SpeechSynthesizer.AllVoices.FirstOrDefault(
                v => string.Equals(v.DisplayName, wanted, StringComparison.OrdinalIgnoreCase));

            if (match is not null)
            {
                _synth.Voice = match;
                LastUsedVoiceName = match.DisplayName;
                return;
            }
        }

        // Chưa cấu hình giọng cho ngôn ngữ này, hoặc giọng đã cấu hình không tồn tại trên máy
        // (chưa cài gói ngôn ngữ). Lùi về giọng đã chọn — vẫn đọc được, chỉ là sai âm vị. Việc
        // báo cho người dùng là của Program.cs, không phải của engine.
        if (SelectedVoice is { } fallback)
        {
            var info = SpeechSynthesizer.AllVoices.FirstOrDefault(
                v => string.Equals(v.DisplayName, fallback.Name, StringComparison.OrdinalIgnoreCase));
            if (info is not null) _synth.Voice = info;
        }

        LastUsedVoiceName = SelectedVoice?.Name;
    }
```

- [ ] **Step 3b-bis: Thêm no-op vào `SapiTtsEngine`**

`ITtsEngine` có **ba** hiện thực, không phải hai: `WinRtTtsEngine`, `FakeTtsEngine`, và
`SapiTtsEngine` — cái cuối vẫn còn tồn tại và Task 7 mới xoá. Thêm thành viên vào interface làm
`SapiTtsEngine` không compile, nên nó cũng phải có. Thêm vào `src/VirtualMicTts/Tts/SapiTtsEngine.cs`
ngay dưới `SetVolume` (dòng 41):

```csharp
    /// <summary>
    /// Không làm gì: engine này sắp bị xoá (Task 7) và chưa bao giờ dùng được giọng tiếng Việt,
    /// nên tự chọn giọng ở đây là vô nghĩa. Chỉ tồn tại để interface đủ thành viên.
    /// </summary>
    public void ConfigureAutoVoice(bool enabled,
                                   string voiceVi, string voiceEn,
                                   double vietnameseThreshold)
    {
    }
```

Ba dòng bỏ đi này biến mất cùng cả file ở Task 7. Đó là cái giá rẻ hơn so với việc dồn phần xoá
của Task 7 lên sớm — muốn xoá `SapiTtsEngine` thì phải sửa `Program.cs` cùng lúc, và như vậy hai
task nhập thành một khối lớn hơn mức cần.

- [ ] **Step 3c: Cập nhật `FakeTtsEngine`**

Trong `tests/VirtualMicTts.Tests/Fakes/SpeechQueueFakes.cs`, thêm vào `FakeTtsEngine`
(ngay dưới `public void SetVolume(int volume) { }`):

```csharp
    public bool AutoVoiceEnabled { get; private set; }

    public void ConfigureAutoVoice(bool enabled,
                                   string voiceVi, string voiceEn,
                                   double vietnameseThreshold) => AutoVoiceEnabled = enabled;
```

- [ ] **Step 4: Chạy test để chắc nó pass**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo
```

Kỳ vọng: PASS. Tổng 168 + 6 = **174 test**. `SpeechQueueTests` phải vẫn xanh **không sửa gì** —
đó là bằng chứng `SpeechQueue` không bị đụng tới.

- [ ] **Step 5: Commit**

```bash
git add src/VirtualMicTts/Tts/ tests/VirtualMicTts.Tests/
git commit -m "feat: engine tu chon giong theo ngon ngu chu dao cua text

Dat o tang engine chu khong o SpeechQueue du cho do da co san
Func<AppSettings> va lam o do thi khoi doi interface. Ly do: SpeechQueue la
file giu ca bon bat bien an toan BB-1..BB-4 voi 25 test quanh no. Giu no dong
bang dang gia hon la tiet kiem mot thanh vien interface. SpeechQueueTests van
xanh khong sua gi -- day la bang chung.

Nguong truyen vao qua ConfigureAutoVoice thay vi de engine doc AppSettings,
de tang TTS khong phu thuoc tang cau hinh.

ApplyAutoVoice goi trong vung semaphore ngay truoc khi tong hop: gan Voice
giua luc dang tong hop la dung cai race ma viec khoa menu Giong luc dang doc
da co tranh.

KHONG doi SelectedVoice: thuoc tinh do giu nghia 'giong da cau hinh/chon tay',
va ca canh bao luc khoi dong lan dau tick tren tray deu dua vao no.

Them LastUsedVoiceName de test kiem duoc va de chan doan khi doc sai giong."
```

---

### Task 7: Ghép vào `Program.cs` và `TrayApp`

**Files:**
- Modify: `src/VirtualMicTts/Program.cs:31` (dựng engine), `:43` + `:113-118` (khởi động),
  `:211` (`ReloadSettings`)
- Modify: `src/VirtualMicTts/TrayApp.cs` (checkbox mới)
- Delete: `src/VirtualMicTts/Tts/SapiTtsEngine.cs`
- Delete: `tests/VirtualMicTts.Tests/SapiTtsEngineTests.cs`
- Modify: `src/VirtualMicTts/VirtualMicTts.csproj:15` (bỏ package `System.Speech`)

**Interfaces:**
- Consumes: `WinRtTtsEngine` (Task 4), `ConfigureAutoVoice` (Task 6),
  `TtsSettings` ba trường mới (Task 5).
- Produces: không gì cho task sau.

- [ ] **Step 1: Thay engine trong `Program.cs`**

Đổi dòng 31:

```csharp
        using var tts = new WinRtTtsEngine();
```

- [ ] **Step 2: Áp dụng cấu hình tự chọn giọng lúc khởi động**

Trong `Program.cs`, ngay sau `tts.SetVolume(settings.Tts.Volume);` (dòng 43), thêm:

```csharp
        tts.ConfigureAutoVoice(settings.Tts.AutoVoice, settings.Tts.VoiceVi, settings.Tts.VoiceEn,
                               settings.Tts.VietnameseThreshold);
```

- [ ] **Step 3: Sửa cảnh báo khởi động cho đúng với chế độ tự chọn giọng**

Thay khối dòng 113-118 (`if (tts.SelectedVoice is { } voice && !voice.Culture.StartsWith("en"...`).
Khối cảnh báo "không tìm thấy giọng đã cấu hình" ở dòng 106-111 **giữ nguyên** — nó nói về
`tts.voice`, còn khối mới nói về `tts.voiceByLanguage`, hai chuyện khác nhau:

```csharp
            // Cảnh báo "không có giọng en" chỉ đúng khi tự chọn giọng đang TẮT. Khi bật, giọng
            // en chỉ là một trong nhiều giọng và SelectedVoice không phải giọng thực sự dùng,
            // nên cảnh báo cũ sẽ nổ oan mỗi lần người dùng đặt voice là giọng tiếng Việt.
            if (!settings.Tts.AutoVoice &&
                tts.SelectedVoice is { } voice &&
                !voice.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                tray.Notify(NotifyLevel.Warning,
                    $"Máy không có giọng en-US nào. Đang dùng '{voice.Name}' ({voice.Culture}), " +
                    "chất lượng đọc tiếng Anh có thể kém.");
            }

            // Spec §8: giọng cấu hình cho một ngôn ngữ mà máy không có thì phải nói ra một lần
            // lúc này, không phải mỗi câu — Windows chặn balloon liên tiếp và người dùng sẽ mất
            // luôn cảnh báo thật.
            if (settings.Tts.AutoVoice)
            {
                var available = tts.GetVoices();
                bool Missing(string name) =>
                    !available.Any(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));

                if (Missing(settings.Tts.VoiceVi))
                {
                    tray.Notify(NotifyLevel.Warning,
                        $"Chưa có giọng tiếng Việt '{settings.Tts.VoiceVi}'. Cài bằng lệnh " +
                        "PowerShell quyền admin: Add-WindowsCapability -Online -Name " +
                        "\"Language.TextToSpeech~~~vi-VN~0.0.1.0\". Tạm dùng " +
                        $"'{tts.SelectedVoice?.Name}' thay thế.");
                }

                if (Missing(settings.Tts.VoiceEn))
                {
                    tray.Notify(NotifyLevel.Warning,
                        $"Chưa có giọng tiếng Anh '{settings.Tts.VoiceEn}' — tạm dùng " +
                        $"'{tts.SelectedVoice?.Name}' thay thế.");
                }
            }
```

- [ ] **Step 4: Áp dụng lại khi tải lại cấu hình**

Trong `ReloadSettings`, ngay sau `tts.SetVolume(settings.Tts.Volume);` (dòng 211), thêm:

```csharp
        tts.ConfigureAutoVoice(settings.Tts.AutoVoice, settings.Tts.VoiceVi, settings.Tts.VoiceEn,
                               settings.Tts.VietnameseThreshold);
```

- [ ] **Step 5: Thêm checkbox vào `TrayApp`**

Trong `src/VirtualMicTts/TrayApp.cs`, thêm field cạnh `_remoteItem`:

```csharp
    private readonly ToolStripMenuItem _autoVoiceItem;
```

Trong constructor, cạnh chỗ khởi tạo `_remoteItem`:

```csharp
        _autoVoiceItem = new ToolStripMenuItem("Tự chọn giọng theo ngôn ngữ") { CheckOnClick = true };
```

Thêm handler cạnh handler của `_remoteItem`:

```csharp
        _autoVoiceItem.Click += (_, _) =>
        {
            var s = _getSettings();
            var updated = s with { Tts = s.Tts with { AutoVoice = _autoVoiceItem.Checked } };
            _setSettings(updated);
            // Gọi engine trực tiếp, KHÔNG gọi _reload(): _reload đọc lại settings.json từ đĩa
            // nên sẽ ném đi đúng thay đổi vừa đặt trong bộ nhớ. Hai checkbox có sẵn
            // (_monitorItem, _remoteItem) không cần bước này vì SpeechQueue đọc AppSettings
            // sống mỗi lần; còn engine thì cache nên phải nói lại cho nó.
            _tts.ConfigureAutoVoice(updated.Tts.AutoVoice, updated.Tts.VoiceVi, updated.Tts.VoiceEn,
                                    updated.Tts.VietnameseThreshold);
        };
```

Đưa vào menu — thay khối `menu.Items.AddRange` để `_autoVoiceItem` nằm ngay trên `_voiceMenu`:

```csharp
            _statusItem,
            new ToolStripSeparator(),
            _autoVoiceItem,
            _voiceMenu,
            _rateMenu,
```

Trong `SyncCheckboxes` (dòng 177-183), thêm:

```csharp
        _autoVoiceItem.Checked = s.Tts.AutoVoice;
```

Trong `RebuildVoiceMenu`, thay handler `item.Click` (dòng 198-204):

```csharp
            item.Click += (_, _) =>
            {
                _tts.SelectVoice(name);
                var s = _getSettings();
                // Chọn tay nghĩa là muốn tay: tự bỏ tick "Tự chọn giọng theo ngôn ngữ", nếu
                // không người dùng chọn giọng rồi thấy app vẫn đọc bằng giọng khác.
                var updated = s with { Tts = s.Tts with { Voice = name, AutoVoice = false } };
                _setSettings(updated);
                _tts.ConfigureAutoVoice(false, updated.Tts.VoiceVi, updated.Tts.VoiceEn,
                                        updated.Tts.VietnameseThreshold);
                // SyncCheckboxes gọi RebuildVoiceMenu bên trong nó, nên câu này thay cho lời
                // gọi RebuildVoiceMenu() cũ chứ không phải thêm vào.
                SyncCheckboxes();
            };
```

Cuối cùng, khoá mục này lúc đang đọc — cùng chỗ đã khoá `_voiceMenu`/`_rateMenu` (dòng 141-142
và 153-154), vì `ConfigureAutoVoice` chạm vào engine y như `SelectVoice`:

```csharp
            _autoVoiceItem.Enabled = false;   // trong nhánh Speaking
```
```csharp
            _autoVoiceItem.Enabled = true;    // trong nhánh Sẵn sàng
```

- [ ] **Step 6: Xoá engine cũ và package không còn dùng**

```bash
git rm src/VirtualMicTts/Tts/SapiTtsEngine.cs tests/VirtualMicTts.Tests/SapiTtsEngineTests.cs
```

Trong `src/VirtualMicTts/VirtualMicTts.csproj`, xoá dòng 15:

```xml
    <PackageReference Include="System.Speech" Version="8.0.0" />
```

Xoá cả engine cũ thay vì để lại: WinRT thấy 31 giọng còn SAPI thấy 12, nên nó không phải đường
lùi có ích — chỉ là code chết mang theo một dependency.

Còn hai comment nhắc tên lớp cũ, sửa cả hai (nếu không, người đọc sau sẽ đi tìm một lớp không
tồn tại — và cả hai comment đang giải thích chính xác cái semaphore mà engine mới vẫn giữ):
- `src/VirtualMicTts/Program.cs:168` — đổi `semaphore của SapiTtsEngine` → `semaphore của WinRtTtsEngine`
- `src/VirtualMicTts/TrayApp.cs:136` — đổi `semaphore của SapiTtsEngine` → `semaphore của WinRtTtsEngine`

Hai tài liệu cũ (`docs/superpowers/plans/2026-08-18-*`, `docs/superpowers/specs/2026-08-18-*`)
cũng nhắc `SapiTtsEngine` — **để nguyên**. Đó là bản ghi lịch sử của đợt làm trước, sửa lại là
làm sai lịch sử.

- [ ] **Step 7: Chạy toàn bộ test**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && dotnet test tests/VirtualMicTts.Tests/VirtualMicTts.Tests.csproj --nologo
```

Kỳ vọng: PASS. Tổng 174 − 7 (test của `SapiTtsEngine`) = **167 test**. Đây là lần duy nhất
tổng số test được giảm, và chỉ vì xoá engine cũ.

- [ ] **Step 8: Publish và chạy thật**

```bash
export PATH="/c/Program Files/dotnet:$PATH" && taskkill //F //IM VirtualMicTts.exe 2>/dev/null; dotnet publish src/VirtualMicTts/VirtualMicTts.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish --nologo
```

Kỳ vọng: `Build succeeded`. Sau đó chạy `publish/VirtualMicTts.exe`, mở menu tray và xác nhận:
mục "Tự chọn giọng theo ngôn ngữ" có mặt và **đang được tick**; menu "Giọng" liệt kê nhiều hơn
12 giọng và có `Microsoft An`.

- [ ] **Step 9: Commit**

```bash
git add -A src tests
git commit -m "feat: ghep WinRtTtsEngine vao app, xoa SapiTtsEngine va System.Speech

Xoa engine cu thay vi de lai: WinRT thay 31 giong con SAPI thay 12, nen no
khong phai duong lui co ich -- chi la code chet mang theo mot dependency.

Sua canh bao khoi dong: canh bao 'may khong co giong en' chi dung khi tu chon
giong dang TAT. Khi bat, SelectedVoice khong phai giong thuc su dung nen canh
bao cu se no oan moi lan nguoi dung dat voice la giong tieng Viet.

Them canh bao mot lan luc khoi dong cho giong cau hinh ma may khong co, kem
nguyen van lenh Add-WindowsCapability de cai goi vi-VN. Mot lan luc khoi dong
chu khong phai moi cau: Windows chan balloon lien tiep va nguoi dung se mat
luon canh bao that.

Chon tay mot giong trong menu Giong tu bo tick 'Tu chon giong theo ngon ngu' --
chon tay nghia la muon tay, neu khong nguoi dung chon giong roi thay app van
doc bang giong khac.

Tong test 174 -> 167 vi xoa 7 test cua SapiTtsEngine. Day la lan duy nhat
tong so test giam."
```

---

### Task 8: Kiểm tra thủ công đầu-cuối

Không có test tự động nào chứng minh được điều quan trọng nhất: Typeless phiên âm đúng. Task này
là việc của người, và nó là tiêu chí hoàn thành số 3 và 4 của spec.

**Files:**
- Modify: `docs/superpowers/plans/2026-08-18-virtual-mic-tts-manual-checklist.md`

- [ ] **Step 1: Thêm mục checklist**

Thêm vào `docs/superpowers/plans/2026-08-18-virtual-mic-tts-manual-checklist.md`, ngay trên
mục `## Tinh chỉnh độ trễ`:

```markdown
## Đọc văn bản lẫn tiếng Việt và tiếng Anh

- [ ] Menu tray có mục "Tự chọn giọng theo ngôn ngữ" và mặc định ĐANG được tick
- [ ] Menu "Giọng" liệt kê nhiều hơn 12 giọng, và có `Microsoft An (vi-VN)`
- [ ] Sao chép "Tôi cần deploy cái service này lên production trước sprint review." rồi bấm
      `Ctrl+Alt+S` → giọng Việt đọc, và Typeless ra đúng cả phần tiếng Việt lẫn tám từ tiếng
      Anh: deploy, service, production, sprint review
- [ ] Sao chép một câu tiếng Anh thuần → giọng Anh đọc (không hồi quy so với trước)
- [ ] Bỏ tick "Tự chọn giọng theo ngôn ngữ" → văn bản tiếng Việt bị đọc bằng giọng đã chọn tay
      (nghe sai âm vị) — xác nhận checkbox thực sự có tác dụng
- [ ] Chọn tay một giọng trong menu "Giọng" → checkbox "Tự chọn giọng" TỰ BỎ TICK
- [ ] Đặt `tts.voiceByLanguage.vi` thành một tên không tồn tại, bấm "Tải lại cấu hình" → balloon
      cảnh báo nêu tên giọng sai và nguyên văn lệnh `Add-WindowsCapability`; app vẫn đọc được
      bằng giọng lùi, KHÔNG crash
- [ ] Đặt `tts.vietnameseThreshold` thành `0.9`, tải lại → câu lẫn Việt-Anh giờ bị đọc bằng
      giọng Anh (xác nhận ngưỡng có tác dụng), rồi đặt lại `0.05`
- [ ] Tiếng Việt viết KHÔNG DẤU ("toi can deploy cai service nay") → bị đọc bằng giọng Anh.
      Đây là giới hạn đã biết ghi ở spec §3.3, KHÔNG phải lỗi
- [ ] Đổi `tts.rate` sang `5`, tải lại → đọc nhanh hơn rõ rệt nhưng Typeless vẫn phiên âm đúng;
      đổi sang `-5` → đọc chậm hơn
```

- [ ] **Step 2: Người dùng chạy checklist**

Dừng ở đây và báo người dùng chạy 10 mục trên. **Không tự đánh dấu hoàn thành** — không có
Typeless và tai người thì không xác nhận được.

- [ ] **Step 3: Commit**

```bash
git add docs/superpowers/plans/2026-08-18-virtual-mic-tts-manual-checklist.md
git commit -m "docs: them 10 buoc checklist cho van ban lan Viet-Anh

Gom ca cac buoc xac nhan tung num co tac dung that (bo tick checkbox, doi
nguong sang 0.9, doi rate) chu khong chi buoc duong hanh phuc -- mot num
khong lam gi ma van pass checklist la num vo dung.

Ghi ro tieng Viet khong dau bi doc bang giong Anh la GIOI HAN DA BIET theo
spec muc 3.3, khong phai loi, de nguoi chay checklist khong bao loi oan."
```

---

### Task 9: Cập nhật tài liệu

**Files:**
- Modify: `README.md`
- Modify: `docs/superpowers/specs/2026-08-27-mixed-language-tts-design.md` (§3.1 thang tốc độ)

- [ ] **Step 1: Sửa dải tốc độ trong spec cho khớp thực tế**

Trong `docs/superpowers/specs/2026-08-27-mixed-language-tts-design.md`, thay dòng nói về thang
tốc độ trong §3.1:

```markdown
- Thang tốc độ: `-10..10` (hợp đồng `ITtsEngine.SetRate`, giữ nguyên) → WinRT
  `Options.SpeakingRate`. WinRT cho phép `0.5..6.0`, nhưng chỉ map tới **`0.5..3.0`**: audio này
  nuôi một bộ ASR chứ không nuôi tai người, và đọc quá nhanh làm giảm độ chính xác phiên âm nên
  phần trên của dải là giá trị không dùng được. Menu "Tốc độ" giữ nguyên `-5..5`.
```

- [ ] **Step 2: Cập nhật `README.md`**

Thêm vào mục cấu hình của `README.md`, sau các dòng `remoteHotkey.*`:

```markdown
### Đọc văn bản lẫn tiếng Việt và tiếng Anh

App tự chọn giọng theo ngôn ngữ chủ đạo của đoạn text. Cần cài gói giọng tiếng Việt một lần,
bằng PowerShell quyền Administrator:

```powershell
Add-WindowsCapability -Online -Name "Language.TextToSpeech~~~vi-VN~0.0.1.0"
```

Lệnh này tải từ Windows Update và có thể mất 15–60 phút mà không hiện tiến trình. Đừng Ctrl+C:
ngắt giữa thao tác servicing có thể để lại trạng thái dở dang phải `DISM /Cleanup-Image` mới dọn.

- `tts.autoVoice` — bật (mặc định) thì tự chọn giọng; tắt thì luôn dùng `tts.voice`
- `tts.voiceByLanguage.vi` / `tts.voiceByLanguage.en` — tên giọng cho từng ngôn ngữ. Để trống
  hoặc bỏ hẳn thì dùng mặc định (`Microsoft An` / `Microsoft Zira Desktop`)
- `tts.vietnameseThreshold` — tỷ lệ chữ cái có dấu tiếng Việt để coi đoạn text là tiếng Việt.
  Mặc định `0.05`, cố ý thấp: giọng Việt đọc từ tiếng Anh thì bộ nhận dạng vẫn nghe được, còn
  giọng Anh đọc chữ Việt thì hỏng hẳn

**Giới hạn đã biết:** tiếng Việt viết KHÔNG DẤU sẽ bị đọc bằng giọng tiếng Anh, vì không có
tín hiệu nào để nhận ra nó là tiếng Việt.
```

- [ ] **Step 3: Commit**

```bash
git add README.md docs/superpowers/specs/2026-08-27-mixed-language-tts-design.md
git commit -m "docs: README huong dan cai goi vi-VN, spec sua dai toc do 0.5..3.0

Spec truoc ghi 0.5..6.0 -- do la dai ma WinRT API cho phep, khong phai dai
ma app dung. Sua cho khop implementation kem ly do: audio nay nuoi bo ASR
chu khong nuoi tai nguoi.

README ghi ro lenh Add-WindowsCapability co the mat 15-60 phut khong hien
tien trinh va dung Ctrl+C -- de nguoi dung khong tuong no treo roi ngat giua
thao tac servicing."
```

---

## Tự soát kế hoạch

**1. Phủ spec:**

| Yêu cầu spec | Task |
|---|---|
| §3.1 WinRT thay System.Speech | 2, 4, 7 |
| §3.1 TFM bump | 2 |
| §3.1 đọc WAV header | 4 |
| §3.1 map thang tốc độ | 3 |
| §3.1 giữ semaphore | 4 |
| §3.2 một giọng, không tách đoạn | 6 (không có code tách đoạn nào) |
| §3.3 ngưỡng thấp bất đối xứng | 1, 5 |
| §5.1 `LanguageDetector` | 1 |
| §5.2 `ConfigureAutoVoice` | 6 |
| §5.3 `TrayApp` checkbox + chọn tay bỏ tick | 7 |
| §6 cấu hình | 5 |
| §7 không đổi bất biến an toàn | 6 (SpeechQueueTests xanh không sửa) |
| §8 xử lý lỗi thiếu giọng | 6 (lùi), 7 (cảnh báo một lần) |
| §10 test tự động | 1, 3, 4, 5, 6 |
| §10 kiểm tra thủ công | 8 |
| §11 tiêu chí hoàn thành | 8 |

Không có mục nào của spec thiếu task.

**2. Quét placeholder:** không có "TBD"/"TODO"/"tương tự Task N". Mọi bước code đều có code thật.

**3. Nhất quán kiểu:**
- `LanguageDetector.Detect(string?, double) -> string` — định nghĩa Task 1, dùng Task 6. Khớp.
- `SpeakingRateMap.ToSpeakingRate(int) -> double` — định nghĩa Task 3, dùng Task 4. Khớp.
- `ConfigureAutoVoice(bool, string, string, double)` — định nghĩa Task 6,
  dùng Task 7 (hai chỗ), hiện thực trong fake Task 6. Khớp cả bốn chỗ.
- `TtsSettings` 7 tham số (`Voice, Rate, Volume, AutoVoice, VoiceVi, VoiceEn, VietnameseThreshold`)
  — định nghĩa Task 5, dùng Task 6/7. Khớp.
- `WinRtTtsEngine.LastUsedVoiceName` — định nghĩa Task 6, chỉ dùng trong test Task 6. Khớp.
- `TtsVoice(Name, Culture)` — đã có sẵn; Task 4 map từ `VoiceInformation.DisplayName/Language`.

**4. Số test theo từng task:** 122 → 135 (T1) → 135 (T2) → 146 (T3) → 158 (T4) → 168 (T5) →
174 (T6) → 167 (T7, xoá 7 test engine cũ) → 167 (T8, T9).
