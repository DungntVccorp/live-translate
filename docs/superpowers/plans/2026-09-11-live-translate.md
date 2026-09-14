# LiveTranslate v1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **ĐÃ THỰC HIỆN XONG — và vòng review cuối nhánh đã sửa code vượt quá tài liệu này.**
> Review cuối tìm ra ba lỗi chặn trong chính các khối code mẫu ở dưới, đều cùng một hình dạng:
> app hỏng đúng như thiết kế dự liệu rồi không nói cho ai biết. Bản sửa nằm ở commit
> `fix: them tang quan sat cho loi thiet bi, het quota va mat mang` và **không** được chép ngược
> vào các khối code dưới đây.
>
> Vì vậy: **đọc code thật và đặc tả, đừng đọc các khối code trong tài liệu này như hiện trạng.**
> Đặc tả mục 7 mô tả hành vi xử lý lỗi sau cùng. Tài liệu này giữ lại nguyên trạng vì lập luận
> "vì sao" của nó vẫn đúng, chỉ phần "viết gì" là đã cũ ở vài chỗ.

**Goal:** Một exe riêng bắt âm thanh cuộc họp trên `CABLE Input`, dịch trực tiếp sang tiếng Việt qua Gemini Live API, phát ra tai nghe — sống sót qua cuộc họp dài hơn trần phiên 10 phút của API mà không mất tiếng và không trả tiền cho sự im lặng.

**Architecture:** Tách lớp bọc NAudio dùng chung ra thư viện riêng, rồi dựng `LiveTranslate.exe` độc lập. Bốn lớp thuần logic (`EnergyGate`, `WirePacer`, `SessionClock`, `LiveMessages`) mang toàn bộ quyết định và được test kín; bốn lớp mỏng chạm phần cứng và WebSocket thì không unit-test mà kiểm bằng chẩn đoán tại chỗ. `TranslateEngine` chỉ nhìn thấy `IAudioChunkSource` và `IAudioSink`, không bao giờ nhìn thấy tên thiết bị — đó là điều kiện để chiều dịch thứ hai sau này chỉ phải thêm hai hiện thực.

**Tech Stack:** C# / .NET 8, TFM `net8.0-windows10.0.19041.0`, NAudio 2.2.1, `System.Net.WebSockets.ClientWebSocket` và `System.Text.Json` của BCL (không thêm package nào), WinForms cho tray, xUnit 2.9.2 với fake viết tay.

**Spec:** `docs/superpowers/specs/2026-09-11-live-translate-design.md`

## Global Constraints

- Nhánh làm việc: `feat/live-translate` tại chỗ trong `D:\example`. Không tạo worktree.
- Mốc bắt đầu: **168/168 test xanh** tại commit `a788c35`. Sau mỗi task, tổng số test chỉ được tăng, không bao giờ giảm.
- `dotnet` đã có trên PATH (`8.0.424`). Nếu một shell nào đó không thấy, dùng
  `export PATH="/c/Program Files/dotnet:$PATH"` (Bash) hoặc `& "C:\Program Files\dotnet\dotnet.exe"` (PowerShell).
- Mọi text hiển thị cho người dùng và mọi comment trong code: **tiếng Việt có dấu đầy đủ**.
- Thông điệp commit: **ASCII không dấu** (quy ước có chủ ý của dự án, xem `git log`).
- Test framework: xUnit 2.9.2 + **fake viết tay**. Không thêm thư viện mock/assertion nào.
- Các đoạn test trong kế hoạch này **lược bỏ `using Xunit;`**. Thêm nó vào là đúng và cần
  thiết — `ImplicitUsings` không bao gồm xUnit. Việc thêm đó không tính là lệch khỏi kế hoạch,
  nhưng vẫn phải khai trong báo cáo.
- TFM `net8.0-windows10.0.19041.0` cho **mọi** csproj mới.
- **Không thêm NuGet package nào ngoài NAudio 2.2.1.** WebSocket và JSON đều nằm trong BCL.
- `apiKey` **không bao giờ** được ghi ra log, ra màn hình, hay vào thông điệp lỗi.
- **Không bao giờ `git add -A` trần.** Luôn giới hạn đường dẫn:
  `git add -A -- src tests docs VirtualMicTts.sln`. Lý do không phải lý thuyết: ở lần chạy đầu,
  `git add -A` đã quét một thư mục `..claude/` lạc trong repo — **hai** dấu chấm, nên luật
  `.claude/` trong `.gitignore` không bắt được — và commit luôn một file chứa token vào lịch sử
  nhánh. Luật ignore đã được vá, nhưng đường dẫn giới hạn là lớp chặn thứ hai.
- Hằng số đo được, dùng nguyên văn, không làm tròn lại: chunk **3200 byte**, vào **16000 Hz**,
  ra **24000 Hz**, ngân sách nhịp **32000 byte/giây**, xoay phiên **510 giây**.

### Sai lệch có chủ ý so với spec

**1. Thư viện tên `VirtualMicTts.Audio`, không phải `VirtualMicTts.Core`.**
Spec §3.2 ghi `VirtualMicTts.Core`. Hai lý do đổi:
- Trong `src/VirtualMicTts/` **đã có sẵn một thư mục tên `Core/`** (chứa `SpeechQueue.cs`).
  Thêm một project tên `VirtualMicTts.Core` bên cạnh tạo ra hai thứ khác hẳn nhau mang cùng
  một tên, ngay cạnh nhau.
- Namespace của toàn bộ file được chuyển là `VirtualMicTts.Audio`. Đặt tên project trùng
  namespace là quy ước .NET, và **giữ nguyên namespace nghĩa là không phải sửa một dòng
  `using` nào** ở cả `src` lẫn `tests`.

Nội dung thư viện không đổi so với spec — vẫn đúng năm file đó.

**2. `TranscriptLog` gộp vào Task 8 thay vì đứng riêng.**
Spec §5.4 vẽ nó như một nhánh riêng của luồng. Trong code nó là một lớp ghi file 40 dòng mà
chỉ `TranslateEngine` gọi. Tách thành task riêng thì reviewer không có gì để bác bỏ độc lập.

**3. Đóng WebSocket bằng `CloseOutputAsync`, không phải `CloseAsync`.**
Spec §3.6 ghi "`CloseAsync` trước, `await` vòng nhận sau, kèm timeout 2s" — đúng ý định, nhưng
vẫn còn chỗ bế tắc. `CloseAsync` gửi frame đóng **rồi chờ peer trả lời**, mà câu trả lời chỉ đến
qua vòng nhận; chờ nó trong khi vòng nhận đang chờ mình là khoá chéo. `CloseOutputAsync` gửi
frame đóng rồi trả về ngay, vòng nhận thấy frame `Close` và tự kết thúc. Cùng ý định của spec,
nhưng không còn đường nào treo được. Đây chính là lỗi spike đã mắc và treo 4 phút.

**4. `LiveTranslate` không dùng `WasapiDeviceCatalog` của thư viện dùng chung.**
Spec §3.2 chuyển cả `IAudioDeviceCatalog` và `WasapiDeviceCatalog` sang thư viện, và kế hoạch
này vẫn chuyển đúng như thế — chúng là một mảng liền mạch, tách đôi ra hai project mới là chỗ
gây rối. Nhưng `LiveTranslate` chỉ dùng `DeviceMatcher` và `MediaFoundationWaveFormatAdapter`:
`IAudioOutputDevice` được nặn cho phát một lượt rồi kết thúc (`CreatePlayer` cho mỗi lần đọc),
còn dịch trực tiếp cần một `WasapiOut` sống suốt buổi và cần `MMDevice` thô để mở
`WasapiLoopbackCapture`. Nên `LiveTranslate` tự liệt kê thiết bị, dùng lại `DeviceMatcher`
cho phần logic khớp tên.

---

### Task 1: Tách thư viện `VirtualMicTts.Audio`

Chuyển năm file dùng chung ra project riêng để `LiveTranslate` tham chiếu được mà không phải
kéo theo cả app TTS. `AudioRouter` và `IAudioRouter` **ở lại** `VirtualMicTts`: chúng phát trọn
một `byte[]` rồi kết thúc, đúng cho TTS một lượt và sai hoàn toàn cho stream sống dài, nên
`LiveTranslate` không bao giờ dùng tới.

Điểm mấu chốt khiến task này an toàn: namespace giữ nguyên là `VirtualMicTts.Audio`, nên
**không có file `.cs` nào bị sửa nội dung**. Nếu cuối task `git diff` cho thấy có `.cs` bị sửa
nội dung thì đã làm sai.

**Files:**
- Create: `src/VirtualMicTts.Audio/VirtualMicTts.Audio.csproj`
- Move: `src/VirtualMicTts/Audio/DeviceMatcher.cs` → `src/VirtualMicTts.Audio/DeviceMatcher.cs`
- Move: `src/VirtualMicTts/Audio/IAudioDeviceCatalog.cs` → `src/VirtualMicTts.Audio/IAudioDeviceCatalog.cs`
- Move: `src/VirtualMicTts/Audio/IWaveFormatAdapter.cs` → `src/VirtualMicTts.Audio/IWaveFormatAdapter.cs`
- Move: `src/VirtualMicTts/Audio/MediaFoundationWaveFormatAdapter.cs` → `src/VirtualMicTts.Audio/MediaFoundationWaveFormatAdapter.cs`
- Move: `src/VirtualMicTts/Audio/WasapiDeviceCatalog.cs` → `src/VirtualMicTts.Audio/WasapiDeviceCatalog.cs`
- Modify: `src/VirtualMicTts/VirtualMicTts.csproj`
- Modify: `VirtualMicTts.sln`

**Interfaces:**
- Consumes: (không có — task đầu tiên)
- Produces: namespace `VirtualMicTts.Audio` với `IAudioDeviceCatalog`, `IAudioOutputDevice`,
  `WasapiDeviceCatalog`, `DeviceMatcher`, `IWaveFormatAdapter`, `MediaFoundationWaveFormatAdapter`
  — nay nằm trong assembly `VirtualMicTts.Audio.dll`, tham chiếu được từ project bất kỳ.

- [ ] **Step 1: Ghi nhận mốc trước khi động vào gì**

```bash
dotnet test --nologo -v q
```

Expected: `Passed! - Failed: 0, Passed: 168, Skipped: 0, Total: 168`

Nếu con số khác 168, **dừng lại** và báo — mốc trong kế hoạch này sai, đừng đoán.

- [ ] **Step 2: Tạo csproj cho thư viện**

Create `src/VirtualMicTts.Audio/VirtualMicTts.Audio.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>VirtualMicTts.Audio</RootNamespace>
    <AssemblyName>VirtualMicTts.Audio</AssemblyName>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="NAudio" Version="2.2.1" />
  </ItemGroup>

</Project>
```

Không có `UseWindowsForms` ở đây: thư viện này chỉ bọc NAudio, không chạm UI.

- [ ] **Step 3: Chuyển năm file bằng `git mv`**

Dùng `git mv` chứ không phải copy-rồi-xoá, để git ghi nhận là đổi chỗ và lịch sử từng file
đi theo.

```bash
git mv src/VirtualMicTts/Audio/DeviceMatcher.cs                    src/VirtualMicTts.Audio/DeviceMatcher.cs
git mv src/VirtualMicTts/Audio/IAudioDeviceCatalog.cs              src/VirtualMicTts.Audio/IAudioDeviceCatalog.cs
git mv src/VirtualMicTts/Audio/IWaveFormatAdapter.cs               src/VirtualMicTts.Audio/IWaveFormatAdapter.cs
git mv src/VirtualMicTts/Audio/MediaFoundationWaveFormatAdapter.cs src/VirtualMicTts.Audio/MediaFoundationWaveFormatAdapter.cs
git mv src/VirtualMicTts/Audio/WasapiDeviceCatalog.cs              src/VirtualMicTts.Audio/WasapiDeviceCatalog.cs
```

Kiểm rằng đúng hai file còn lại:

```bash
ls -1 src/VirtualMicTts/Audio/
```

Expected: chỉ `AudioRouter.cs` và `IAudioRouter.cs`.

- [ ] **Step 4: Cho `VirtualMicTts` tham chiếu thư viện**

Modify `src/VirtualMicTts/VirtualMicTts.csproj` — thêm vào `ItemGroup` đang chứa
`PackageReference Include="NAudio"`:

```xml
  <ItemGroup>
    <PackageReference Include="NAudio" Version="2.2.1" />
    <ProjectReference Include="..\VirtualMicTts.Audio\VirtualMicTts.Audio.csproj" />
  </ItemGroup>
```

- [ ] **Step 5: Thêm project vào solution**

```bash
dotnet sln VirtualMicTts.sln add src/VirtualMicTts.Audio/VirtualMicTts.Audio.csproj --solution-folder src
```

- [ ] **Step 6: Build và chạy lại toàn bộ test**

```bash
dotnet build --nologo -v q && dotnet test --nologo -v q
```

Expected: build 0 error 0 warning, và `Passed: 168, Total: 168` — **đúng con số cũ**.
Task này không thêm test nào vì không thêm hành vi nào; nó chỉ đổi chỗ code.

- [ ] **Step 7: Xác nhận không file `.cs` nào bị sửa nội dung**

```bash
git diff --cached --stat; git status --short
```

Expected: chỉ thấy các dòng `R` (renamed) cho năm file `.cs`, cộng với `VirtualMicTts.csproj`,
`VirtualMicTts.sln` và file csproj mới. **Không được có dòng nào báo `.cs` có nội dung thay đổi.**
Nếu có, nghĩa là ai đó sửa namespace hoặc `using` — hoàn tác phần đó, nó không cần thiết.

- [ ] **Step 8: Commit**

```bash
git add -A -- src tests docs VirtualMicTts.sln
git commit -m "refactor: tach VirtualMicTts.Audio thanh thu vien dung chung

Namespace giu nguyen VirtualMicTts.Audio nen khong file .cs nao bi sua noi dung.
AudioRouter/IAudioRouter o lai VirtualMicTts: chung phat tron mot byte[] roi ket
thuc, LiveTranslate khong dung toi.

Co-Authored-By: Claude Opus 5 (1M context) <noreply@anthropic.com>"
```

---

### Task 2: Dựng hai project mới và `EnergyGate`

Task này vừa dựng khung cho `LiveTranslate`, vừa giao thành phần thuần logic đầu tiên. Dựng
khung không đứng riêng được: một solution có thêm hai project rỗng thì reviewer không có gì để
xét ngoài "nó build".

`EnergyGate` là lý do app này không đốt tiền. Đo được ở spec §2.1: VB-CABLE **giữ stream sống
vĩnh viễn** và bơm silence ở full rate, nên không có cổng thì client stream im lặng lên Gemini
suốt cuộc họp — 115 MB/giờ cho hư không.

**Files:**
- Create: `src/LiveTranslate/LiveTranslate.csproj`
- Create: `src/LiveTranslate/Core/EnergyGate.cs`
- Create: `tests/LiveTranslate.Tests/LiveTranslate.Tests.csproj`
- Test: `tests/LiveTranslate.Tests/EnergyGateTests.cs`
- Modify: `VirtualMicTts.sln`

**Interfaces:**
- Consumes: `VirtualMicTts.Audio` (Task 1) — qua ProjectReference, chưa dùng tới trong task này.
- Produces: `LiveTranslate.Core.EnergyGate` với
  `EnergyGate(float threshold, TimeSpan hangover)`,
  `bool ShouldSend(ReadOnlySpan<byte> pcm16, TimeSpan now)`,
  `static float Peak(ReadOnlySpan<byte> pcm16)`.

- [ ] **Step 1: Tạo hai csproj và thêm vào solution**

Create `src/LiveTranslate/LiveTranslate.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>LiveTranslate</RootNamespace>
    <AssemblyName>LiveTranslate</AssemblyName>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="NAudio" Version="2.2.1" />
    <ProjectReference Include="..\VirtualMicTts.Audio\VirtualMicTts.Audio.csproj" />
  </ItemGroup>

  <ItemGroup>
    <None Update="settings.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
    </None>
  </ItemGroup>

  <PropertyGroup Condition="'$(PublishSingleFile)' == 'true'">
    <IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>
    <EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>
  </PropertyGroup>

</Project>
```

Create `tests/LiveTranslate.Tests/LiveTranslate.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>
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
    <ProjectReference Include="..\..\src\LiveTranslate\LiveTranslate.csproj" />
  </ItemGroup>

</Project>
```

```bash
dotnet sln VirtualMicTts.sln add src/LiveTranslate/LiveTranslate.csproj --solution-folder src
dotnet sln VirtualMicTts.sln add tests/LiveTranslate.Tests/LiveTranslate.Tests.csproj --solution-folder tests
```

- [ ] **Step 2: Tạo `Program.cs` tạm**

`OutputType=WinExe` mà không có `Main` thì build đỏ ngay với `CS5001`. Và project test tham
chiếu `LiveTranslate`, nên thiếu file này là **mọi test của task này cũng không chạy được**.
Task 9 thay hẳn file này bằng phần nối dây thật.

Create `src/LiveTranslate/Program.cs`:

```csharp
namespace LiveTranslate;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Khung tạm cho tới Task 9. Tồn tại để project WinExe có entry point mà build được.
        ApplicationConfiguration.Initialize();
        MessageBox.Show("LiveTranslate chưa được nối dây. Xem Task 9 của kế hoạch.",
                        "LiveTranslate", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
```

Kiểm rằng khung build được trước khi viết test:

```bash
dotnet build src/LiveTranslate --nologo -v q
```

Expected: 0 error, 0 warning.

- [ ] **Step 3: Viết test đỏ cho `EnergyGate`**

Create `tests/LiveTranslate.Tests/EnergyGateTests.cs`:

```csharp
using LiveTranslate.Core;

namespace LiveTranslate.Tests;

public class EnergyGateTests
{
    private const float Threshold = 0.005f;
    private static readonly TimeSpan Hangover = TimeSpan.FromMilliseconds(600);

    /// <summary>Chunk PCM 16-bit mono toàn số 0 — đúng thứ VB-CABLE bơm ra khi rảnh.</summary>
    private static byte[] Silence(int samples = 1600) => new byte[samples * 2];

    /// <summary>Chunk có biên độ đặt trước, tính theo tỉ lệ của toàn thang.</summary>
    private static byte[] Tone(float amplitude, int samples = 1600)
    {
        var pcm = new byte[samples * 2];
        var value = (short)(amplitude * short.MaxValue);
        for (var i = 0; i < samples; i++)
            BitConverter.GetBytes(value).CopyTo(pcm, i * 2);
        return pcm;
    }

    [Fact]
    public void Peak_cua_im_lang_tuyet_doi_la_khong()
    {
        Assert.Equal(0f, EnergyGate.Peak(Silence()));
    }

    [Fact]
    public void Peak_doc_dung_bien_do()
    {
        // Sai số cho phép vì short.MaxValue là 32767 còn chia thì dùng 32768.
        Assert.InRange(EnergyGate.Peak(Tone(0.5f)), 0.49f, 0.51f);
    }

    [Fact]
    public void Im_lang_thi_khong_gui()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        Assert.False(gate.ShouldSend(Silence(), TimeSpan.Zero));
    }

    [Fact]
    public void Co_tieng_thi_gui()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        Assert.True(gate.ShouldSend(Tone(0.9f), TimeSpan.Zero));
    }

    [Fact]
    public void Bien_do_dung_bang_nguong_thi_khong_tinh_la_tieng()
    {
        // Chặt hơn: phải LỚN HƠN ngưỡng. Nếu không thì một ngưỡng 0 sẽ cho cả im lặng đi qua.
        var gate = new EnergyGate(threshold: 0.5f, Hangover);
        Assert.False(gate.ShouldSend(Tone(0.5f), TimeSpan.Zero));
    }

    [Fact]
    public void Nguong_bang_khong_van_chan_duoc_im_lang_tuyet_doi()
    {
        var gate = new EnergyGate(threshold: 0f, Hangover);
        Assert.False(gate.ShouldSend(Silence(), TimeSpan.Zero));
    }

    [Fact]
    public void Trong_hangover_thi_im_lang_van_duoc_gui()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        gate.ShouldSend(Tone(0.9f), TimeSpan.FromSeconds(1));
        // Đuôi từ cuối câu nằm ở đây. Cắt là mất chữ.
        Assert.True(gate.ShouldSend(Silence(), TimeSpan.FromSeconds(1.5)));
    }

    [Fact]
    public void Dung_bien_hangover_van_con_duoc_gui()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        gate.ShouldSend(Tone(0.9f), TimeSpan.FromSeconds(1));
        Assert.True(gate.ShouldSend(Silence(), TimeSpan.FromSeconds(1.6)));
    }

    [Fact]
    public void Qua_hangover_thi_ngung_gui()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        gate.ShouldSend(Tone(0.9f), TimeSpan.FromSeconds(1));
        Assert.False(gate.ShouldSend(Silence(), TimeSpan.FromSeconds(1.7)));
    }

    [Fact]
    public void Tieng_moi_lam_moi_lai_hangover()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        gate.ShouldSend(Tone(0.9f), TimeSpan.FromSeconds(1));
        gate.ShouldSend(Tone(0.9f), TimeSpan.FromSeconds(1.5));
        Assert.True(gate.ShouldSend(Silence(), TimeSpan.FromSeconds(2.0)));
    }

    [Fact]
    public void Chua_tung_co_tieng_thi_khong_gui_du_thoi_gian_troi_bao_lau()
    {
        // Bẫy đã mắc một lần trong spike: mốc "lần cuối có tiếng" khởi tạo bằng
        // TimeSpan.MinValue rồi đem trừ sẽ tràn TimeSpan và ném OverflowException.
        var gate = new EnergyGate(Threshold, Hangover);
        Assert.False(gate.ShouldSend(Silence(), TimeSpan.FromHours(10)));
    }
}
```

- [ ] **Step 4: Chạy test, xác nhận đỏ**

```bash
dotnet test tests/LiveTranslate.Tests --nologo -v q
```

Expected: FAIL — không biên dịch được, `The type or namespace name 'EnergyGate' could not be found`.

- [ ] **Step 5: Hiện thực `EnergyGate`**

Create `src/LiveTranslate/Core/EnergyGate.cs`:

```csharp
namespace LiveTranslate.Core;

/// <summary>
/// Quyết định một chunk PCM 16-bit mono có đáng gửi lên API hay không.
/// </summary>
/// <remarks>
/// Đây không phải tối ưu, đây là lõi. Đo được trên máy đích: VB-CABLE giữ stream sống vĩnh viễn
/// và bơm silence ở full rate kể cả khi không có gì phát — khác hẳn endpoint phần cứng vốn im
/// hẳn khi rảnh. Không có lớp này thì client stream im lặng lên Gemini suốt cuộc họp.
/// Đo thực tế: chặn được 86,8% lưu lượng ở mật độ nói ~11%.
/// </remarks>
public sealed class EnergyGate
{
    private readonly float _threshold;
    private readonly TimeSpan _hangover;

    // Nullable chứ KHÔNG phải TimeSpan.MinValue: sw.Elapsed - TimeSpan.MinValue tràn TimeSpan
    // và ném OverflowException. Bẫy này đã làm chết một lần chạy spike.
    private TimeSpan? _lastVoice;

    public EnergyGate(float threshold, TimeSpan hangover)
    {
        _threshold = threshold;
        _hangover = hangover;
    }

    /// <summary>Biên độ đỉnh của chunk, theo tỉ lệ 0..1 của toàn thang.</summary>
    public static float Peak(ReadOnlySpan<byte> pcm16)
    {
        var peak = 0f;
        for (var i = 0; i + 2 <= pcm16.Length; i += 2)
        {
            var sample = Math.Abs(BitConverter.ToInt16(pcm16.Slice(i, 2)) / 32768f);
            if (sample > peak) peak = sample;
        }
        return peak;
    }

    /// <summary>
    /// Có gửi chunk này không. Phải LỚN HƠN ngưỡng mới tính là có tiếng — nếu chỉ cần bằng thì
    /// ngưỡng 0 sẽ cho cả im lặng tuyệt đối đi qua, tức là mất sạch tác dụng của cổng.
    /// </summary>
    public bool ShouldSend(ReadOnlySpan<byte> pcm16, TimeSpan now)
    {
        if (Peak(pcm16) > _threshold) _lastVoice = now;
        return _lastVoice is not null && now - _lastVoice.Value <= _hangover;
    }
}
```

- [ ] **Step 6: Chạy test, xác nhận xanh**

```bash
dotnet test --nologo -v q
```

Expected: `Failed: 0`. Tổng test = **168 + 11 = 179**.

- [ ] **Step 7: Commit**

```bash
git add -A -- src tests docs VirtualMicTts.sln
git commit -m "feat: dung project LiveTranslate va EnergyGate

Cong nang luong la loi chu khong phai toi uu: VB-CABLE bom silence full rate
vinh vien nen khong co cong thi stream im lang len API suot cuoc hop. Do duoc
tren spike: chan 86,8% luu luong.

Nguong dung so sanh LON HON de nguong 0 van chan duoc im lang tuyet doi.
Moc lan cuoi co tieng dung nullable, khong dung TimeSpan.MinValue (tran TimeSpan).

Co-Authored-By: Claude Opus 5 (1M context) <noreply@anthropic.com>"
```

---

### Task 3: `WirePacer` và `SessionClock`

Hai bộ đếm thời gian thuần, gộp một task vì cùng là chính sách theo đồng hồ và mỗi cái chỉ
khoảng hai chục dòng.

`WirePacer` là bài học đắt nhất của spike. Một bản trước đó chặn nhịp bằng mức đầy của buffer;
vì `ReadFully = true` khiến resampler tự đệm silence và không bao giờ trả 0, vòng lặp chạy hết
tốc độ mạng — **gửi 213 kB/s thay vì 32 kB/s, gấp 6,7 lần** — và ăn `1011 Resource exhausted`
ở giây thứ 19. Ngân sách theo thời gian trôi cũng chính là thứ cho phép đẩy bù sau khi xoay
phiên, nên không mất tiếng trong lúc hở.

`SessionClock` giữ mốc 510 giây, chừa 30 giây biên trước mốc `goAway` 540,6s đo được trên hai
phiên. Ta chủ động đóng trước nên không bao giờ chạm `1008 PolicyViolation` — lỗi mà server
trả về khi client không tự đóng sau `goAway`.

**Files:**
- Create: `src/LiveTranslate/Core/WirePacer.cs`
- Create: `src/LiveTranslate/Core/SessionClock.cs`
- Test: `tests/LiveTranslate.Tests/WirePacerTests.cs`
- Test: `tests/LiveTranslate.Tests/SessionClockTests.cs`

**Interfaces:**
- Consumes: (không có)
- Produces:
  - `LiveTranslate.Core.WirePacer`: `const int BytesPerSecond = 32000`,
    `bool MayProduce(TimeSpan elapsed)`, `void Produced(int bytes)`
  - `LiveTranslate.Core.SessionClock`: `SessionClock(TimeSpan rotateAfter)`,
    `void SessionOpened(TimeSpan now)`, `void GoAwayReceived()`, `bool ShouldRotate(TimeSpan now)`

- [ ] **Step 1: Viết test đỏ cho `WirePacer`**

Create `tests/LiveTranslate.Tests/WirePacerTests.cs`:

```csharp
using LiveTranslate.Core;

namespace LiveTranslate.Tests;

public class WirePacerTests
{
    private const int Chunk = 3200;   // 100ms @ 16kHz mono 16-bit

    [Fact]
    public void Luc_bat_dau_chua_duoc_san_xuat_gi()
    {
        var pacer = new WirePacer();
        Assert.False(pacer.MayProduce(TimeSpan.Zero));
    }

    [Fact]
    public void Sau_100ms_duoc_san_xuat_dung_mot_chunk()
    {
        var pacer = new WirePacer();
        Assert.True(pacer.MayProduce(TimeSpan.FromMilliseconds(100)));
        pacer.Produced(Chunk);
        Assert.False(pacer.MayProduce(TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public void Thoi_gian_troi_tiep_thi_lai_duoc_san_xuat()
    {
        var pacer = new WirePacer();
        pacer.Produced(Chunk);
        Assert.False(pacer.MayProduce(TimeSpan.FromMilliseconds(100)));
        Assert.True(pacer.MayProduce(TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public void Khong_cho_chay_nhanh_hon_real_time_du_goi_lien_tuc()
    {
        // Đây chính là kịch bản đã đốt quota: vòng lặp gọi liên tục, không ai chặn.
        var pacer = new WirePacer();
        var now = TimeSpan.FromSeconds(1);
        var sent = 0;
        while (pacer.MayProduce(now) && sent < 1000)
        {
            pacer.Produced(Chunk);
            sent++;
        }
        // 1 giây audio = 32000 byte = đúng 10 chunk. Không hơn một cái nào.
        Assert.Equal(10, sent);
    }

    [Fact]
    public void San_xuat_het_ngan_sach_roi_thi_phai_cho_dong_ho_duoi_kip()
    {
        var pacer = new WirePacer();
        pacer.Produced(WirePacer.BytesPerSecond);   // đã gửi đủ 1 giây audio

        // Đúng mốc 1 giây: ngân sách vừa tiêu hết sạch, không còn gì để gửi.
        Assert.False(pacer.MayProduce(TimeSpan.FromSeconds(1)));

        // Đồng hồ nhích 50ms là ngân sách mở lại ngay, dù 50ms chỉ đáng 1600 byte — chưa đầy
        // một chunk. Đó là CÓ Ý: bộ đếm này tính theo byte chứ không theo chunk, vì engine gọi
        // Produced(n) với số byte thật đọc được, không phải với một kích thước cố định.
        Assert.True(pacer.MayProduce(TimeSpan.FromMilliseconds(1050)));
    }

    [Fact]
    public void San_xuat_vuot_ngan_sach_khong_lam_hong_phep_tinh()
    {
        // Không có đường nào trong app làm điều này, nhưng nếu có thì bộ đếm phải khoá cho tới
        // khi đồng hồ đuổi kịp, chứ không được lật dấu rồi mở cổng bừa.
        var pacer = new WirePacer();
        pacer.Produced(WirePacer.BytesPerSecond * 5);   // 5 giây audio ở thời điểm 1 giây

        Assert.False(pacer.MayProduce(TimeSpan.FromSeconds(1)));
        Assert.False(pacer.MayProduce(TimeSpan.FromSeconds(5)));
        Assert.True(pacer.MayProduce(TimeSpan.FromSeconds(6)));
    }

    [Fact]
    public void Ngan_sach_dung_32000_byte_moi_giay()
    {
        // Khoá hằng số: 16000 Hz × 2 byte. Sai chỗ này là sai toàn bộ chi phí.
        Assert.Equal(32000, WirePacer.BytesPerSecond);
    }
}
```

- [ ] **Step 2: Chạy test, xác nhận đỏ**

```bash
dotnet test tests/LiveTranslate.Tests --nologo -v q
```

Expected: FAIL — `The type or namespace name 'WirePacer' could not be found`.

- [ ] **Step 3: Hiện thực `WirePacer`**

Create `src/LiveTranslate/Core/WirePacer.cs`:

```csharp
namespace LiveTranslate.Core;

/// <summary>
/// Ngân sách gửi theo đồng hồ thực: không bao giờ được sản xuất nhanh hơn real-time.
/// </summary>
/// <remarks>
/// Đo được trên spike: chặn nhịp bằng mức đầy của buffer KHÔNG hoạt động, vì
/// <c>BufferedWaveProvider.ReadFully = true</c> khiến resampler tự đệm silence khi cạn và
/// không bao giờ trả 0 byte. Mà bỏ <c>ReadFully</c> cũng không được: <c>MediaFoundationTransform</c>
/// đóng băng vĩnh viễn ở trạng thái end-of-stream ngay khi nguồn trả 0 một lần. Hai cái bẫy
/// kẹp nhau, lối ra là đồng hồ. Bản sai đã gửi 213 kB/s thay vì 32 kB/s và chết quota ở giây 19.
///
/// Ngân sách theo thời gian trôi cũng chính là thứ cho phép đẩy bù sau khi xoay phiên: trong
/// lúc hở, đồng hồ vẫn chạy nên phần tồn đọng được gửi nốt thay vì mất.
/// </remarks>
public sealed class WirePacer
{
    /// <summary>16000 Hz × 2 byte mỗi mẫu. API bắt buộc định dạng này.</summary>
    public const int BytesPerSecond = 32000;

    private long _produced;

    public bool MayProduce(TimeSpan elapsed) => _produced < Due(elapsed);

    public void Produced(int bytes) => _produced += bytes;

    private static long Due(TimeSpan elapsed) => (long)(elapsed.TotalSeconds * BytesPerSecond);
}
```

- [ ] **Step 4: Viết test đỏ cho `SessionClock`**

Create `tests/LiveTranslate.Tests/SessionClockTests.cs`:

```csharp
using LiveTranslate.Core;

namespace LiveTranslate.Tests;

public class SessionClockTests
{
    private static readonly TimeSpan RotateAfter = TimeSpan.FromSeconds(510);

    private static SessionClock Opened(TimeSpan at)
    {
        var clock = new SessionClock(RotateAfter);
        clock.SessionOpened(at);
        return clock;
    }

    [Fact]
    public void Chua_toi_han_thi_khong_xoay()
    {
        var clock = Opened(TimeSpan.Zero);
        Assert.False(clock.ShouldRotate(TimeSpan.FromSeconds(509)));
    }

    [Fact]
    public void Dung_han_thi_xoay()
    {
        var clock = Opened(TimeSpan.Zero);
        Assert.True(clock.ShouldRotate(TimeSpan.FromSeconds(510)));
    }

    [Fact]
    public void Han_tinh_tu_luc_phien_mo_chu_khong_phai_tu_luc_app_chay()
    {
        // Phiên thứ hai mở ở giây 600 thì hạn của nó là 1110, không phải 510.
        var clock = Opened(TimeSpan.FromSeconds(600));
        Assert.False(clock.ShouldRotate(TimeSpan.FromSeconds(1109)));
        Assert.True(clock.ShouldRotate(TimeSpan.FromSeconds(1110)));
    }

    [Fact]
    public void goAway_kich_xoay_ngay_lap_tuc()
    {
        // Lưới an toàn: nếu Google rút ngắn mốc xuống dưới 510s thì đây là thứ cứu.
        var clock = Opened(TimeSpan.Zero);
        clock.GoAwayReceived();
        Assert.True(clock.ShouldRotate(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Mo_phien_moi_thi_xoa_co_goAway_cua_phien_cu()
    {
        var clock = Opened(TimeSpan.Zero);
        clock.GoAwayReceived();
        clock.SessionOpened(TimeSpan.FromSeconds(600));
        Assert.False(clock.ShouldRotate(TimeSpan.FromSeconds(601)));
    }

    [Fact]
    public void Mot_phien_khong_xoay_hai_lan_vi_co_cu_sot_lai()
    {
        // Sau khi xoay, phiên mới phải sống trọn 510s của nó.
        var clock = Opened(TimeSpan.Zero);
        Assert.True(clock.ShouldRotate(TimeSpan.FromSeconds(510)));
        clock.SessionOpened(TimeSpan.FromSeconds(511));
        Assert.False(clock.ShouldRotate(TimeSpan.FromSeconds(900)));
    }
}
```

- [ ] **Step 5: Chạy test, xác nhận đỏ**

```bash
dotnet test tests/LiveTranslate.Tests --nologo -v q
```

Expected: FAIL — `The type or namespace name 'SessionClock' could not be found`.

- [ ] **Step 6: Hiện thực `SessionClock`**

Create `src/LiveTranslate/Core/SessionClock.cs`:

```csharp
namespace LiveTranslate.Core;

/// <summary>
/// Quyết định khi nào xoay sang phiên WebSocket mới.
/// </summary>
/// <remarks>
/// Đo được trên hai phiên liên tiếp: server gửi <c>goAway</c> ở 540,7s và 540,6s — tức 9:00,6
/// vào mỗi phiên — rồi abort đúng 50,0s sau lần <c>goAway</c> gần nhất. Và cả hai phiên đều
/// chết bằng <c>1008 PolicyViolation — client failed to close the connection after receiving
/// a GoAway signal</c>: đóng sau <c>goAway</c> là NGHĨA VỤ của client.
///
/// Nên ta xoay chủ động ở 510s, chừa 30s biên, và không bao giờ để server phải cảnh báo.
/// <see cref="GoAwayReceived"/> chỉ là lưới an toàn phòng khi Google đổi mốc.
/// </remarks>
public sealed class SessionClock
{
    private readonly TimeSpan _rotateAfter;
    private TimeSpan _openedAt;
    private bool _goAwaySeen;

    public SessionClock(TimeSpan rotateAfter) => _rotateAfter = rotateAfter;

    public void SessionOpened(TimeSpan now)
    {
        _openedAt = now;
        // Xoá cờ của phiên cũ. Không xoá thì phiên mới xoay ngay lập tức và app quay vòng.
        _goAwaySeen = false;
    }

    public void GoAwayReceived() => _goAwaySeen = true;

    public bool ShouldRotate(TimeSpan now) => _goAwaySeen || now - _openedAt >= _rotateAfter;
}
```

- [ ] **Step 7: Chạy toàn bộ test, xác nhận xanh**

```bash
dotnet test --nologo -v q
```

Expected: `Failed: 0`. Tổng test = **179 + 7 + 6 = 192**.

- [ ] **Step 8: Commit**

```bash
git add -A -- src tests docs VirtualMicTts.sln
git commit -m "feat: WirePacer va SessionClock

WirePacer: ngan sach 32000 byte/giay theo dong ho thuc. Chan nhip bang muc day
buffer KHONG chay duoc vi ReadFully=true khien resampler tu dem silence; bo
ReadFully cung khong duoc vi MediaFoundationTransform dong bang o end-of-stream.
Ban sai da gui 213 kB/s thay vi 32 kB/s va chet quota o giay 19.

SessionClock: xoay chu dong o 510s, chua 30s bien truoc moc goAway 540,6s do
duoc tren hai phien. Server bat client tu dong sau goAway, khong thi 1008.

Co-Authored-By: Claude Opus 5 (1M context) <noreply@anthropic.com>"
```

---

### Task 4: `LiveMessages` — giao thức dây

Task quan trọng nhất của kế hoạch. Đây là nơi cất toàn bộ kiến thức **trái tài liệu chính thức**
mà spike mua bằng lỗi server thật, và test ở đây tồn tại để không ai vô tình "sửa cho đúng doc"
rồi làm chết app:

- `inputAudioTranscription` và `outputAudioTranscription` nằm ở **cấp `setup`**, không trong
  `generationConfig`. Tài liệu để chúng trong `generationConfig`; server trả về
  `1007 InvalidPayloadData — Unknown name "inputAudioTranscription" at 'setup.generation_config'`.
- Base64 không được để encoder mặc định escape. `JavaScriptEncoder.Default` biến `+` thành
  `+` — vẫn hợp lệ nhưng phồng payload vô ích trên đường gửi liên tục.

`Parse` **ném** `JsonException` khi JSON hỏng, và trả về `ServerEvent` rỗng khi JSON hợp lệ mà
không chứa gì ta quan tâm. Đây là phân vai có chủ ý: lớp thuần nói thật về dữ liệu hỏng, còn
`LiveSession` (Task 7) mới là chỗ quyết định rằng một frame hỏng không được giết cả phiên họp.

**Files:**
- Create: `src/LiveTranslate/Core/LiveMessages.cs`
- Test: `tests/LiveTranslate.Tests/LiveMessagesTests.cs`

**Interfaces:**
- Consumes: (không có)
- Produces:
  - `LiveTranslate.Core.ServerEvent` — record với `bool SetupComplete`, `string? InputTranscript`,
    `string? InputLanguage`, `string? OutputTranscript`, `byte[]? Audio`,
    `string? ResumptionHandle`, `string? GoAwayTimeLeft`
  - `LiveTranslate.Core.LiveMessages` — `const string Model`, `const int WireRate = 16000`,
    `const int BackRate = 24000`, `const int ChunkBytes = 3200`,
    `static string Setup(string targetLanguageCode, bool echoTargetLanguage, string? resumeHandle)`,
    `static string AudioChunk(byte[] pcm16, int count)`,
    `static ServerEvent Parse(string json)`

- [ ] **Step 1: Viết test đỏ**

Create `tests/LiveTranslate.Tests/LiveMessagesTests.cs`:

```csharp
using System.Text.Json;
using LiveTranslate.Core;

namespace LiveTranslate.Tests;

public class LiveMessagesTests
{
    private static JsonElement SetupBody(string? handle = null)
    {
        var doc = JsonDocument.Parse(LiveMessages.Setup("vi", echoTargetLanguage: true, handle));
        return doc.RootElement.GetProperty("setup").Clone();
    }

    // ---------- dựng setup ----------

    [Fact]
    public void Setup_dung_ten_model_da_do_duoc()
    {
        Assert.Equal("models/gemini-3.5-live-translate-preview",
                     SetupBody().GetProperty("model").GetString());
    }

    [Fact]
    public void Hai_truong_transcription_nam_o_cap_setup_KHONG_trong_generationConfig()
    {
        // Test này khoá kiến thức mua bằng lỗi server 1007. Tài liệu Google nói ngược lại.
        // Nếu ai đó "sửa cho đúng doc", test này đỏ trước khi app chết ngoài đời.
        var setup = SetupBody();

        Assert.True(setup.TryGetProperty("inputAudioTranscription", out _));
        Assert.True(setup.TryGetProperty("outputAudioTranscription", out _));

        var gen = setup.GetProperty("generationConfig");
        Assert.False(gen.TryGetProperty("inputAudioTranscription", out _));
        Assert.False(gen.TryGetProperty("outputAudioTranscription", out _));
    }

    [Fact]
    public void Setup_chi_xin_mot_phuong_thuc_tra_ve_la_AUDIO()
    {
        var modalities = SetupBody().GetProperty("generationConfig").GetProperty("responseModalities");
        Assert.Equal(1, modalities.GetArrayLength());
        Assert.Equal("AUDIO", modalities[0].GetString());
    }

    [Fact]
    public void Setup_mang_dung_cau_hinh_dich()
    {
        var cfg = SetupBody().GetProperty("generationConfig").GetProperty("translationConfig");
        Assert.Equal("vi", cfg.GetProperty("targetLanguageCode").GetString());
        Assert.True(cfg.GetProperty("echoTargetLanguage").GetBoolean());
    }

    [Fact]
    public void Khong_co_handle_thi_khong_gan_sessionResumption()
    {
        // Hình dạng setup KHÔNG có trường này đã được server chấp nhận. Đừng đụng vào nó
        // khi chưa cần.
        Assert.False(SetupBody().TryGetProperty("sessionResumption", out _));
    }

    [Fact]
    public void Chuoi_rong_cung_tinh_la_khong_co_handle()
    {
        Assert.False(SetupBody(handle: "").TryGetProperty("sessionResumption", out _));
    }

    [Fact]
    public void Co_handle_thi_gan_vao_sessionResumption()
    {
        var setup = SetupBody(handle: "abc123");
        Assert.Equal("abc123", setup.GetProperty("sessionResumption").GetProperty("handle").GetString());
    }

    // ---------- dựng chunk audio ----------

    [Fact]
    public void AudioChunk_mang_dung_mimeType_va_du_lieu()
    {
        var pcm = new byte[] { 1, 2, 3, 4 };
        using var doc = JsonDocument.Parse(LiveMessages.AudioChunk(pcm, pcm.Length));
        var audio = doc.RootElement.GetProperty("realtimeInput").GetProperty("audio");

        Assert.Equal("audio/pcm;rate=16000", audio.GetProperty("mimeType").GetString());
        Assert.Equal(pcm, Convert.FromBase64String(audio.GetProperty("data").GetString()!));
    }

    [Fact]
    public void AudioChunk_chi_gui_dung_so_byte_duoc_yeu_cau()
    {
        // Buffer luôn dài 3200 nhưng lần đọc cuối có thể ngắn hơn. Gửi thừa là gửi rác.
        var pcm = new byte[] { 1, 2, 3, 4, 9, 9, 9, 9 };
        using var doc = JsonDocument.Parse(LiveMessages.AudioChunk(pcm, 4));
        var data = doc.RootElement.GetProperty("realtimeInput").GetProperty("audio")
                      .GetProperty("data").GetString()!;

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, Convert.FromBase64String(data));
    }

    [Fact]
    public void AudioChunk_khong_escape_dau_cong_trong_base64()
    {
        // { 0xFB, 0xFF } cho base64 "+/8=". Encoder mặc định biến '+' thành +,
        // phồng payload vô ích trên một đường gửi chạy suốt cuộc họp.
        var json = LiveMessages.AudioChunk(new byte[] { 0xFB, 0xFF }, 2);

        Assert.DoesNotContain("\\u002B", json);
        Assert.Contains("+/8=", json);
    }

    // ---------- đọc frame từ server ----------

    [Fact]
    public void Parse_doc_duoc_setupComplete()
    {
        Assert.True(LiveMessages.Parse("""{"setupComplete":{}}""").SetupComplete);
    }

    [Fact]
    public void Parse_doc_duoc_goAway_kem_timeLeft()
    {
        // Đo được: timeLeft luôn về dưới dạng CHUỖI "50s", không phải số.
        var ev = LiveMessages.Parse("""{"goAway":{"timeLeft":"50s"}}""");
        Assert.Equal("50s", ev.GoAwayTimeLeft);
    }

    [Fact]
    public void Parse_doc_duoc_goAway_khong_kem_timeLeft()
    {
        // Vẫn phải nhận ra là có goAway, vì đó mới là tín hiệu cần hành động.
        var ev = LiveMessages.Parse("""{"goAway":{}}""");
        Assert.NotNull(ev.GoAwayTimeLeft);
    }

    [Fact]
    public void Parse_doc_duoc_handle_noi_lai()
    {
        var ev = LiveMessages.Parse("""{"sessionResumptionUpdate":{"newHandle":"h-42"}}""");
        Assert.Equal("h-42", ev.ResumptionHandle);
    }

    [Fact]
    public void Handle_rong_thi_coi_nhu_khong_co()
    {
        // Nối lại bằng handle rỗng sẽ bị server từ chối; thà coi như chưa có còn hơn.
        var ev = LiveMessages.Parse("""{"sessionResumptionUpdate":{"newHandle":""}}""");
        Assert.Null(ev.ResumptionHandle);
    }

    [Fact]
    public void Parse_doc_duoc_transcript_hai_chieu()
    {
        var ev = LiveMessages.Parse("""
            {"serverContent":{
              "inputTranscription":{"text":"heavy load,","languageCode":"en"},
              "outputTranscription":{"text":"khi tải nặng,"}}}
            """);

        Assert.Equal("heavy load,", ev.InputTranscript);
        Assert.Equal("en", ev.InputLanguage);
        Assert.Equal("khi tải nặng,", ev.OutputTranscript);
    }

    [Fact]
    public void Parse_doc_duoc_audio_tu_modelTurn()
    {
        var ev = LiveMessages.Parse("""
            {"serverContent":{"modelTurn":{"parts":[{"inlineData":{"data":"AQID"}}]}}}
            """);

        Assert.Equal(new byte[] { 1, 2, 3 }, ev.Audio);
    }

    [Fact]
    public void Nhieu_part_thi_noi_audio_lai_theo_dung_thu_tu()
    {
        var ev = LiveMessages.Parse("""
            {"serverContent":{"modelTurn":{"parts":[
              {"inlineData":{"data":"AQID"}},
              {"inlineData":{"data":"BAUG"}}]}}}
            """);

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, ev.Audio);
    }

    [Fact]
    public void Part_khong_co_inlineData_thi_bo_qua_chu_khong_nem()
    {
        var ev = LiveMessages.Parse("""
            {"serverContent":{"modelTurn":{"parts":[{"text":"xin chào"}]}}}
            """);

        Assert.Null(ev.Audio);
    }

    [Fact]
    public void Frame_khong_hieu_thi_tra_ve_su_kien_rong()
    {
        var ev = LiveMessages.Parse("""{"somethingNew":{"x":1}}""");

        Assert.False(ev.SetupComplete);
        Assert.Null(ev.Audio);
        Assert.Null(ev.InputTranscript);
        Assert.Null(ev.OutputTranscript);
        Assert.Null(ev.ResumptionHandle);
        Assert.Null(ev.GoAwayTimeLeft);
    }

    [Fact]
    public void JSON_hong_thi_nem_JsonException()
    {
        // Lớp thuần nói thật về dữ liệu hỏng. LiveSession mới là chỗ quyết định rằng
        // một frame hỏng không được giết cả phiên họp.
        //
        // ThrowsAny chứ KHÔNG phải Throws: JsonDocument.Parse ném JsonReaderException, một
        // kiểu con internal của JsonException, mà Assert.Throws<T> của xUnit đòi khớp kiểu
        // CHÍNH XÁC. Dùng Throws ở đây thì test đỏ dù code đúng.
        Assert.ThrowsAny<JsonException>(() => LiveMessages.Parse("{khong phai json"));
    }
}
```

- [ ] **Step 2: Chạy test, xác nhận đỏ**

```bash
dotnet test tests/LiveTranslate.Tests --nologo -v q
```

Expected: FAIL — `The type or namespace name 'LiveMessages' could not be found`.

- [ ] **Step 3: Hiện thực `LiveMessages`**

Create `src/LiveTranslate/Core/LiveMessages.cs`:

```csharp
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
    public const string Model = "models/gemini-3.5-live-translate-preview";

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

    public static string Setup(string targetLanguageCode, bool echoTargetLanguage, string? resumeHandle)
    {
        var setup = new JsonObject
        {
            ["model"] = Model,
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
```

- [ ] **Step 4: Chạy toàn bộ test, xác nhận xanh**

```bash
dotnet test --nologo -v q
```

Expected: `Failed: 0`. Tổng test = **192 + 21 = 213**.

- [ ] **Step 5: Commit**

```bash
git add -A -- src tests docs VirtualMicTts.sln
git commit -m "feat: LiveMessages, toan bo giao thuc day Gemini Live

Tap trung mot cho vi model dang preview: ten model va hinh dang cau hinh deu
co the doi, va mot cho de sua thi chi phai sua mot cho.

Hai diem TRAI TAI LIEU, khoa bang test:
- inputAudioTranscription/outputAudioTranscription o cap setup, khong trong
  generationConfig. Dat sai cho: 1007 InvalidPayloadData
- base64 dung encoder relaxed, khong thi '+' thanh \\u002B va phong payload

Parse nem JsonException khi JSON hong; LiveSession moi la cho quyet dinh mot
frame hong khong duoc giet ca phien hop.

Co-Authored-By: Claude Opus 5 (1M context) <noreply@anthropic.com>"
```

---

### Task 5: Cấu hình và kiểm tra cấu hình

Hai luật kiểm tra ở đây không phải hình thức, chúng chặn hai cách hỏng đã biết rõ:

- **Hai `deviceMatch` trỏ cùng một thiết bị** → bản dịch tự quay vào đầu vào, thành vòng lặp
  vô hạn càng lúc càng dày. Phải chặn ở cấu hình, không để người dùng phát hiện bằng tai.
  Và so sánh bằng nhau là **không đủ**: `deviceMatch` khớp theo chuỗi con, nên `"CABLE"` và
  `"CABLE Input"` là hai chuỗi khác nhau nhưng trỏ cùng một thiết bị.
- **`rotateAfterSeconds` ≥ 540** → xoay muộn hơn mốc `goAway` 540,6s đo được, tức là để server
  abort thay vì ta chủ động đóng, tức là ăn `1008 PolicyViolation` mỗi 10 phút.

Hình dạng JSON giữ đúng như spec §6 (lồng: `capture.deviceMatch`, `gate.threshold`…), còn
`AppSettings` là record phẳng. Đây là đúng lối mà `VirtualMicTts` đang dùng: một DTO `SettingsFile`
phản chiếu JSON, một record phẳng cho phần còn lại của app.

**Files:**
- Create: `src/LiveTranslate/Config/AppSettings.cs`
- Create: `src/LiveTranslate/Config/SettingsValidator.cs`
- Create: `src/LiveTranslate/Config/SettingsLoader.cs`
- Create: `src/LiveTranslate/settings.json`
- Test: `tests/LiveTranslate.Tests/SettingsValidatorTests.cs`
- Test: `tests/LiveTranslate.Tests/SettingsLoaderTests.cs`

**Interfaces:**
- Consumes: (không có)
- Produces:
  - `LiveTranslate.Config.AppSettings` — record phẳng với `string ApiKey`,
    `string TargetLanguageCode`, `bool EchoTargetLanguage`, `string CaptureDeviceMatch`,
    `string OutputDeviceMatch`, `float GateThreshold`, `int GateHangoverMs`,
    `int RotateAfterSeconds`; và `static AppSettings Default { get; }`
  - `LiveTranslate.Config.SettingsValidator` — `const int MaxRotateAfterSeconds = 540`,
    `static string? Validate(AppSettings)`, `static string? ValidateBeforeStart(AppSettings)`
  - `LiveTranslate.Config.SettingsLoader` — `static AppSettings FromJson(string json)`,
    `static AppSettings Load(string path)`

- [ ] **Step 1: Viết test đỏ cho `SettingsValidator`**

Create `tests/LiveTranslate.Tests/SettingsValidatorTests.cs`:

```csharp
using LiveTranslate.Config;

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
```

- [ ] **Step 2: Chạy test, xác nhận đỏ**

```bash
dotnet test tests/LiveTranslate.Tests --nologo -v q
```

Expected: FAIL — `The type or namespace name 'AppSettings' could not be found`.

- [ ] **Step 3: Hiện thực `AppSettings` và `SettingsValidator`**

Create `src/LiveTranslate/Config/AppSettings.cs`:

```csharp
namespace LiveTranslate.Config;

/// <summary>
/// Cấu hình đã nạp và đã kiểm, dạng phẳng. Hình dạng JSON lồng nằm ở <c>SettingsFile</c>.
/// </summary>
public sealed record AppSettings(
    string ApiKey,
    string TargetLanguageCode,
    bool EchoTargetLanguage,
    string CaptureDeviceMatch,
    string OutputDeviceMatch,
    float GateThreshold,
    int GateHangoverMs,
    int RotateAfterSeconds)
{
    /// <summary>
    /// Giá trị mặc định, cũng là thứ được ship trong settings.json. Mọi hằng số ở đây đều là
    /// số đo được trên máy đích, không phải số đoán.
    /// </summary>
    public static AppSettings Default { get; } = new(
        ApiKey: "",
        TargetLanguageCode: "vi",
        EchoTargetLanguage: true,
        CaptureDeviceMatch: "CABLE Input",
        OutputDeviceMatch: "Headphones",
        GateThreshold: 0.005f,
        GateHangoverMs: 600,
        RotateAfterSeconds: 510);
}
```

Create `src/LiveTranslate/Config/SettingsValidator.cs`:

```csharp
namespace LiveTranslate.Config;

/// <summary>
/// Trả về thông điệp lỗi tiếng Việt, hoặc <c>null</c> nếu hợp lệ.
/// </summary>
/// <remarks>
/// Thông điệp lỗi KHÔNG BAO GIỜ được chứa <c>ApiKey</c>: chúng đi ra MessageBox và ra log.
/// </remarks>
public static class SettingsValidator
{
    /// <summary>
    /// Đo được trên hai phiên liên tiếp: server gửi goAway ở giây 540,6 của mỗi phiên.
    /// Xoay muộn hơn mốc này là để server abort thay vì ta chủ động đóng.
    /// </summary>
    public const int MaxRotateAfterSeconds = 540;

    public static string? Validate(AppSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.TargetLanguageCode))
            return "targetLanguageCode không được để trống.";

        if (string.IsNullOrWhiteSpace(s.CaptureDeviceMatch))
            return "capture.deviceMatch không được để trống.";

        if (string.IsNullOrWhiteSpace(s.OutputDeviceMatch))
            return "output.deviceMatch không được để trống.";

        if (MayResolveToSameDevice(s.CaptureDeviceMatch, s.OutputDeviceMatch))
            return "capture.deviceMatch và output.deviceMatch có thể trỏ cùng một thiết bị. "
                 + "Bản dịch sẽ bị bắt lại rồi dịch tiếp, thành vòng lặp vô hạn.";

        if (s.GateThreshold is < 0f or > 1f)
            return "gate.threshold phải nằm trong khoảng 0..1.";

        if (s.GateHangoverMs < 0)
            return "gate.hangoverMs không được âm.";

        if (s.RotateAfterSeconds <= 0)
            return "session.rotateAfterSeconds phải lớn hơn 0.";

        if (s.RotateAfterSeconds >= MaxRotateAfterSeconds)
            return $"session.rotateAfterSeconds phải nhỏ hơn {MaxRotateAfterSeconds}. "
                 + "Server gửi goAway ở giây 540,6 của mỗi phiên; xoay muộn hơn thế là để "
                 + "server abort thay vì mình chủ động đóng.";

        return null;
    }

    /// <summary>Kiểm thêm những gì chỉ cần khi thực sự bắt đầu dịch.</summary>
    public static string? ValidateBeforeStart(AppSettings s)
    {
        var error = Validate(s);
        if (error is not null) return error;

        if (string.IsNullOrWhiteSpace(s.ApiKey))
            return "Chưa có apiKey trong settings.json. "
                 + "Lấy key tại https://aistudio.google.com/apikey rồi tải lại cấu hình.";

        return null;
    }

    /// <summary>
    /// deviceMatch khớp theo chuỗi con, nên "CABLE" và "CABLE Input" là hai chuỗi khác nhau
    /// mà trỏ cùng một thiết bị. So sánh bằng nhau thôi là để lọt đúng cái bẫy đó.
    /// </summary>
    private static bool MayResolveToSameDevice(string a, string b) =>
        a.Contains(b, StringComparison.OrdinalIgnoreCase)
        || b.Contains(a, StringComparison.OrdinalIgnoreCase);
}
```

- [ ] **Step 4: Viết test đỏ cho `SettingsLoader`**

Create `tests/LiveTranslate.Tests/SettingsLoaderTests.cs`:

```csharp
using LiveTranslate.Config;

namespace LiveTranslate.Tests;

public class SettingsLoaderTests
{
    private const string Full = """
        {
          "apiKey": "key-cua-toi",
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
```

- [ ] **Step 5: Chạy test, xác nhận đỏ**

```bash
dotnet test tests/LiveTranslate.Tests --nologo -v q
```

Expected: FAIL — `'SettingsLoader' does not contain a definition for 'FromJson'`.

- [ ] **Step 6: Hiện thực `SettingsLoader`**

Create `src/LiveTranslate/Config/SettingsLoader.cs`:

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveTranslate.Config;

/// <summary>
/// Nạp <see cref="AppSettings"/> từ JSON. Tách <see cref="FromJson"/> khỏi <see cref="Load"/>
/// để toàn bộ phần ánh xạ và kiểm tra test được mà không phải chạm đĩa.
/// </summary>
public static class SettingsLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static AppSettings Load(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Không đọc được settings.json tại {path}.", ex);
        }

        return FromJson(text);
    }

    public static AppSettings FromJson(string json)
    {
        SettingsFile? file;
        try
        {
            file = JsonSerializer.Deserialize<SettingsFile>(json, Options);
        }
        catch (JsonException ex)
        {
            // KHÔNG nhắc lại nội dung file trong thông điệp: file chứa apiKey, còn thông điệp
            // thì đi ra MessageBox và ra log.
            throw new InvalidOperationException(
                $"settings.json không phải JSON hợp lệ (dòng {ex.LineNumber}).", ex);
        }

        var d = AppSettings.Default;
        var settings = new AppSettings(
            ApiKey: file?.ApiKey ?? d.ApiKey,
            TargetLanguageCode: file?.TargetLanguageCode ?? d.TargetLanguageCode,
            EchoTargetLanguage: file?.EchoTargetLanguage ?? d.EchoTargetLanguage,
            CaptureDeviceMatch: file?.Capture?.DeviceMatch ?? d.CaptureDeviceMatch,
            OutputDeviceMatch: file?.Output?.DeviceMatch ?? d.OutputDeviceMatch,
            GateThreshold: file?.Gate?.Threshold ?? d.GateThreshold,
            GateHangoverMs: file?.Gate?.HangoverMs ?? d.GateHangoverMs,
            RotateAfterSeconds: file?.Session?.RotateAfterSeconds ?? d.RotateAfterSeconds);

        var error = SettingsValidator.Validate(settings);
        if (error is not null) throw new InvalidOperationException(error);

        return settings;
    }

    /// <summary>
    /// Phản chiếu đúng hình dạng JSON lồng của spec §6. Mọi trường nullable để phân biệt
    /// "người dùng không ghi" với "người dùng ghi giá trị trùng mặc định".
    /// </summary>
    private sealed class SettingsFile
    {
        public string? ApiKey { get; set; }
        public string? TargetLanguageCode { get; set; }
        public bool? EchoTargetLanguage { get; set; }
        public DeviceSection? Capture { get; set; }
        public DeviceSection? Output { get; set; }
        public GateSection? Gate { get; set; }
        public SessionSection? Session { get; set; }

        internal sealed class DeviceSection
        {
            public string? DeviceMatch { get; set; }
        }

        internal sealed class GateSection
        {
            public float? Threshold { get; set; }
            public int? HangoverMs { get; set; }
        }

        internal sealed class SessionSection
        {
            public int? RotateAfterSeconds { get; set; }
        }
    }
}
```

- [ ] **Step 7: Tạo `settings.json` để ship**

Create `src/LiveTranslate/settings.json`:

```json
{
  "apiKey": "",

  "targetLanguageCode": "vi",
  "echoTargetLanguage": true,

  "capture": { "deviceMatch": "CABLE Input" },
  "output":  { "deviceMatch": "Headphones" },

  "gate":    { "threshold": 0.005, "hangoverMs": 600 },
  "session": { "rotateAfterSeconds": 510 }
}
```

`apiKey` rỗng là **có chủ ý**: file này đi vào git và đi theo bản phát hành.

- [ ] **Step 8: Chạy toàn bộ test, xác nhận xanh**

```bash
dotnet test --nologo -v q
```

Expected: `Failed: 0`. Tổng test = **213 + 14 + 8 = 235**.

- [ ] **Step 9: Commit**

```bash
git add -A -- src tests docs VirtualMicTts.sln
git commit -m "feat: cau hinh LiveTranslate va hai luat kiem chan loi da biet

- hai deviceMatch tro cung mot thiet bi bi tu choi: ban dich se tu quay vao dau
  vao thanh vong lap. So sanh bang nhau KHONG du vi deviceMatch khop theo chuoi
  con: CABLE va CABLE Input la hai chuoi khac nhau, cung mot thiet bi
- rotateAfterSeconds >= 540 bi tu choi: do duoc goAway o giay 540,6 moi phien

Thong diep loi khong bao gio chua apiKey; loi JSON hong khong nhac lai noi dung
file. Ca hai deu di ra MessageBox va ra log.

settings.json ship voi apiKey rong, co chu y.

Co-Authored-By: Claude Opus 5 (1M context) <noreply@anthropic.com>"
```

---

### Task 6: Tầng âm thanh — hai giao diện và hai hiện thực

Đây là tầng chạm phần cứng. **Không unit-test** nó: test một `WasapiLoopbackCapture` thật thì
chỉ đang test NAudio và trình điều khiển âm thanh của máy, không test logic của mình. Thay vào
đó task này giao một công cụ đo tại chỗ (`--probe`) và phần kiểm là chạy tay, đối chiếu với
những con số spec §2.1 đã ghi.

Hai giao diện `IAudioChunkSource` và `IAudioSink` là ngoại lệ có chủ ý với nguyên tắc không tạo
giao diện cho một hiện thực — lý do đầy đủ ở spec §3.7. Tóm lại: hiện thực thứ hai (micro thật
và `CABLE-A Input` cho chiều dịch ngược) đã biết chắc sẽ có và đã biết hình dạng, còn nếu không
khoét thì `TranslateEngine` gắn cứng vào loopback và tai nghe.

**Files:**
- Create: `src/LiveTranslate/Audio/IAudioChunkSource.cs`
- Create: `src/LiveTranslate/Audio/IAudioSink.cs`
- Create: `src/LiveTranslate/Audio/DeviceLookup.cs`
- Create: `src/LiveTranslate/Audio/LoopbackSource.cs`
- Create: `src/LiveTranslate/Audio/TranslateStreamPlayer.cs`
- Create: `src/LiveTranslate/Audio/DeviceProbe.cs`
- Modify: `src/LiveTranslate/Program.cs`

**Interfaces:**
- Consumes: `LiveTranslate.Core.LiveMessages.WireRate` / `.BackRate` (Task 4);
  `VirtualMicTts.Audio.DeviceMatcher.FindIndex` và `MediaFoundationWaveFormatAdapter` (Task 1).
- Produces:
  - `LiveTranslate.Audio.IAudioChunkSource` — `string DeviceName`, `void Start()`, `void Stop()`,
    `int Read(byte[] chunk)`, `IDisposable`
  - `LiveTranslate.Audio.IAudioSink` — `string DeviceName`, `void Start()`, `void Stop()`,
    `void Write(byte[] pcm24k)`, `IDisposable`
  - `LiveTranslate.Audio.DeviceLookup` — `static MMDevice? FindRender(MMDeviceEnumerator, string match)`,
    `static IReadOnlyList<string> ActiveRenderNames(MMDeviceEnumerator)`
  - `LiveTranslate.Audio.LoopbackSource(MMDevice)` : `IAudioChunkSource`
  - `LiveTranslate.Audio.TranslateStreamPlayer(MMDevice)` : `IAudioSink`
  - `LiveTranslate.Audio.ProbeResult(string DeviceName, string Format, long Bytes, float Peak)`
    và `DeviceProbe.Measure(MMDevice, TimeSpan)`

- [ ] **Step 1: Viết hai giao diện**

Create `src/LiveTranslate/Audio/IAudioChunkSource.cs`:

```csharp
namespace LiveTranslate.Audio;

/// <summary>
/// Nguồn PCM 16-bit mono 16 kHz cho đường gửi lên API.
/// </summary>
/// <remarks>
/// Tồn tại để <c>TranslateEngine</c> không bao giờ nhìn thấy tên thiết bị hay
/// <c>WasapiLoopbackCapture</c>. Chiều dịch ngược sau này chỉ cần một hiện thực khác đọc từ
/// micro thật — xem spec §3.7 và §10.
/// </remarks>
public interface IAudioChunkSource : IDisposable
{
    string DeviceName { get; }

    void Start();

    void Stop();

    /// <summary>Đọc tối đa <c>chunk.Length</c> byte. Trả về số byte thực sự đọc được.</summary>
    int Read(byte[] chunk);
}
```

Create `src/LiveTranslate/Audio/IAudioSink.cs`:

```csharp
namespace LiveTranslate.Audio;

/// <summary>Đích nhận PCM 16-bit mono 24 kHz mà API trả về.</summary>
public interface IAudioSink : IDisposable
{
    string DeviceName { get; }

    void Start();

    void Stop();

    void Write(byte[] pcm24k);
}
```

- [ ] **Step 2: Viết `DeviceLookup`**

Create `src/LiveTranslate/Audio/DeviceLookup.cs`:

```csharp
using NAudio.CoreAudioApi;
using VirtualMicTts.Audio;

namespace LiveTranslate.Audio;

/// <summary>
/// Tìm endpoint phát theo chuỗi khớp tên.
/// </summary>
/// <remarks>
/// Dùng lại <see cref="DeviceMatcher"/> của thư viện chung cho phần logic khớp tên, nhưng tự
/// liệt kê thiết bị: <c>IAudioOutputDevice</c> được nặn cho phát một lượt rồi kết thúc, còn ở
/// đây cần <see cref="MMDevice"/> thô để mở <c>WasapiLoopbackCapture</c> và để giữ một
/// <c>WasapiOut</c> sống suốt buổi.
/// </remarks>
public static class DeviceLookup
{
    /// <summary>Trả về null nếu không có thiết bị nào khớp. KHÔNG được tự chọn bừa thiết bị khác.</summary>
    public static MMDevice? FindRender(MMDeviceEnumerator enumerator, string match)
    {
        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        var index = DeviceMatcher.FindIndex(devices.Select(d => d.FriendlyName).ToList(), match);

        for (var i = 0; i < devices.Count; i++)
        {
            if (i != index) devices[i].Dispose();
        }

        return index < 0 ? null : devices[index];
    }

    /// <summary>Để báo lỗi cho người dùng biết máy đang có những gì.</summary>
    public static IReadOnlyList<string> ActiveRenderNames(MMDeviceEnumerator enumerator)
    {
        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        var names = devices.Select(d => d.FriendlyName).ToList();
        foreach (var d in devices) d.Dispose();
        return names;
    }
}
```

- [ ] **Step 3: Viết `LoopbackSource`**

Create `src/LiveTranslate/Audio/LoopbackSource.cs`:

```csharp
using LiveTranslate.Core;
using NAudio.CoreAudioApi;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace LiveTranslate.Audio;

/// <summary>Bắt mọi thứ đang render ra một endpoint, đổi về PCM 16-bit mono 16 kHz.</summary>
public sealed class LoopbackSource : IAudioChunkSource
{
    /// <summary>
    /// 10 giây. Đo được: hở khi xoay phiên là 0,83s, nên đây là biên 12 lần. Trong lúc hở,
    /// capture vẫn bơm vào buffer này còn <c>WirePacer</c> vẫn cộng ngân sách — nhờ vậy phần
    /// tồn đọng được gửi nốt thay vì mất tiếng.
    /// </summary>
    private const int BufferSeconds = 10;

    private readonly MMDevice _device;
    private readonly WasapiLoopbackCapture _capture;
    private readonly BufferedWaveProvider _buffer;
    private readonly MediaFoundationResampler _resampler;
    private bool _disposed;

    public LoopbackSource(MMDevice device)
    {
        _device = device;

        // Resampler là thành phần Media Foundation; phải khởi động subsystem trước khi tạo.
        // Gọi nhiều lần an toàn — API này đếm tham chiếu.
        MediaFoundationApi.Startup();

        _capture = new WasapiLoopbackCapture(device);

        // ReadFully = true là CÓ Ý: MediaFoundationTransform đóng băng vĩnh viễn ở trạng thái
        // end-of-stream ngay khi nguồn trả 0 byte một lần. Đệm silence để nó không bao giờ
        // thấy 0. Hệ quả: buffer này KHÔNG chặn nhịp được — việc đó là của WirePacer.
        _buffer = new BufferedWaveProvider(_capture.WaveFormat)
        {
            ReadFully = true,
            DiscardOnBufferOverflow = true,
            BufferDuration = TimeSpan.FromSeconds(BufferSeconds),
        };

        _capture.DataAvailable += (_, e) => _buffer.AddSamples(e.Buffer, 0, e.BytesRecorded);

        _resampler = new MediaFoundationResampler(_buffer, new WaveFormat(LiveMessages.WireRate, 16, 1))
        {
            ResamplerQuality = 60,
        };
    }

    public string DeviceName => _device.FriendlyName;

    public void Start() => _capture.StartRecording();

    public void Stop() => _capture.StopRecording();

    public int Read(byte[] chunk) => _resampler.Read(chunk, 0, chunk.Length);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Thứ tự ngoài vào trong: resampler giữ tham chiếu tới buffer, capture giữ thiết bị.
        try { _capture.StopRecording(); } catch (Exception) { /* đã dừng rồi */ }
        _resampler.Dispose();
        _capture.Dispose();
        _device.Dispose();
    }
}
```

- [ ] **Step 4: Viết `TranslateStreamPlayer`**

Create `src/LiveTranslate/Audio/TranslateStreamPlayer.cs`:

```csharp
using LiveTranslate.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using VirtualMicTts.Audio;

namespace LiveTranslate.Audio;

/// <summary>
/// Một <see cref="WasapiOut"/> sống suốt buổi, được bơm liên tục bằng PCM 24 kHz từ API.
/// </summary>
/// <remarks>
/// Khác hẳn <c>AudioRouter</c> của app TTS, thứ phát trọn một mảng byte rồi kết thúc. Ở đây
/// audio về là một dòng chảy không có điểm cuối: đo được model stream liên tục 96,8% đồng hồ
/// thực suốt phiên, kể cả khi client không gửi gì.
/// </remarks>
public sealed class TranslateStreamPlayer : IAudioSink
{
    /// <summary>30 giây tồn đọng tối đa. Quá thì bỏ mẫu cũ — thà mất tiếng còn hơn trễ dồn.</summary>
    private const int BufferSeconds = 30;

    private const int LatencyMs = 100;

    private readonly MMDevice _device;
    private readonly BufferedWaveProvider _buffer;
    private readonly WasapiOut _player;
    private readonly IWaveProvider _adapted;
    private bool _disposed;

    public TranslateStreamPlayer(MMDevice device)
    {
        _device = device;

        _buffer = new BufferedWaveProvider(new WaveFormat(LiveMessages.BackRate, 16, 1))
        {
            DiscardOnBufferOverflow = true,
            BufferDuration = TimeSpan.FromSeconds(BufferSeconds),
        };

        // Đọc MixFormat một lần rồi dispose AudioClient: mỗi lần chạm property AudioClient mở
        // một tham chiếu COM mới mà không bao giờ giải phóng. Cùng lý do như WasapiDeviceCatalog.
        var client = _device.AudioClient;
        var mix = client.MixFormat;
        client.Dispose();

        // Adapter trả về CHÍNH provider khi định dạng đã khớp, và một wrapper mới khi không.
        // Ở đây gần như luôn không khớp (24 kHz mono so với 48 kHz stereo float).
        _adapted = new MediaFoundationWaveFormatAdapter().Adapt(_buffer, mix);

        _player = new WasapiOut(_device, AudioClientShareMode.Shared, useEventSync: false, LatencyMs);
        _player.Init(_adapted);
    }

    public string DeviceName => _device.FriendlyName;

    public void Start() => _player.Play();

    public void Stop() => _player.Stop();

    public void Write(byte[] pcm24k) => _buffer.AddSamples(pcm24k, 0, pcm24k.Length);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _player.Stop(); } catch (Exception) { /* thiết bị có thể đã biến mất */ }
        _player.Dispose();
        // Chỉ dispose wrapper do adapter tạo mới; nếu định dạng khớp thì _adapted CHÍNH LÀ
        // _buffer, mà BufferedWaveProvider không IDisposable — nên phép thử tham chiếu này
        // vừa tránh double-dispose vừa tránh ép kiểu sai.
        if (!ReferenceEquals(_adapted, _buffer) && _adapted is IDisposable wrapper) wrapper.Dispose();
        _device.Dispose();
    }
}
```

- [ ] **Step 5: Viết `DeviceProbe` và nối vào `Program`**

Create `src/LiveTranslate/Audio/DeviceProbe.cs`:

```csharp
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace LiveTranslate.Audio;

public sealed record ProbeResult(string DeviceName, string Format, long Bytes, float Peak);

/// <summary>
/// Đếm byte loopback và biên độ đỉnh trên một endpoint trong vài giây.
/// </summary>
/// <remarks>
/// Đây là công cụ chẩn đoán rẻ nhất cho mọi báo lỗi "không nghe thấy gì": nó tách bạch
/// "không có tiếng vào" với "có tiếng vào mà không dịch được". Đối chiếu với số đo ở spec §2.1.
/// </remarks>
public static class DeviceProbe
{
    public static ProbeResult Measure(MMDevice device, TimeSpan duration)
    {
        using var capture = new WasapiLoopbackCapture(device);

        var isFloat32 = capture.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat
                        && capture.WaveFormat.BitsPerSample == 32;

        long bytes = 0;
        var peak = 0f;

        capture.DataAvailable += (_, e) =>
        {
            bytes += e.BytesRecorded;
            if (!isFloat32) return;   // chỉ đọc được biên độ khi mix format đúng float32
            for (var i = 0; i + 4 <= e.BytesRecorded; i += 4)
            {
                var v = Math.Abs(BitConverter.ToSingle(e.Buffer, i));
                if (v > peak) peak = v;
            }
        };

        capture.StartRecording();
        Thread.Sleep(duration);
        capture.StopRecording();
        Thread.Sleep(300);   // chờ callback cuối cùng ráo

        return new ProbeResult(device.FriendlyName, capture.WaveFormat.ToString(), bytes, peak);
    }
}
```

Modify `src/LiveTranslate/Program.cs` — thay toàn bộ nội dung:

```csharp
using System.Globalization;
using System.Text;
using LiveTranslate.Audio;
using NAudio.CoreAudioApi;

namespace LiveTranslate;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        if (args.Length > 0 && args[0] == "--probe")
        {
            RunProbe(args);
            return;
        }

        // Task 9 thay chỗ này bằng phần nối dây thật.
        MessageBox.Show("LiveTranslate chưa được nối dây. Xem Task 9 của kế hoạch.",
                        "LiveTranslate", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static void RunProbe(string[] args)
    {
        var match = args.Length > 1 ? args[1] : "CABLE Input";
        var seconds = args.Length > 2
            ? int.Parse(args[2], CultureInfo.InvariantCulture)
            : 12;

        using var enumerator = new MMDeviceEnumerator();
        var device = DeviceLookup.FindRender(enumerator, match);

        if (device is null)
        {
            var danhSach = string.Join("\n  ", DeviceLookup.ActiveRenderNames(enumerator));
            WriteProbeResult($"Không tìm thấy thiết bị khớp \"{match}\".\n\nĐang có:\n  {danhSach}\n");
            return;
        }

        var result = DeviceProbe.Measure(device, TimeSpan.FromSeconds(seconds));
        device.Dispose();

        WriteProbeResult(
            $"Thiết bị     : {result.DeviceName}\n"
            + $"Định dạng    : {result.Format}\n"
            + $"Byte bắt được: {result.Bytes:N0} trong {seconds}s\n"
            + $"Biên độ đỉnh : {result.Peak:N4}\n");
    }

    /// <summary>
    /// Ghi ra file chứ KHÔNG hiện hộp thoại.
    /// </summary>
    /// <remarks>
    /// Đây là đường chẩn đoán dòng lệnh: nó phải chạy xong và thoát mà không cần ai bấm nút,
    /// nếu không thì script và quy trình tự động sẽ treo ở hộp thoại. Đường tương tác có hộp
    /// thoại là menu "Kiểm tra thiết bị" trong khay hệ thống (Task 9), dùng chung
    /// <c>DeviceProbe</c> nhưng khác chỗ hiển thị.
    /// </remarks>
    private static void WriteProbeResult(string text)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "probe-result.txt");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }
}
```

- [ ] **Step 6: Build và kiểm tay — hai phép đo, đối chiếu spec §2.1**

```bash
dotnet build --nologo -v q
dotnet test --nologo -v q
```

Expected: 0 error, và test vẫn **235** (task này không thêm test — nó là tầng phần cứng).

Rồi chạy hai lần. Mode `--probe` ghi ra file rồi tự thoát, không hiện hộp thoại nào — nên
chạy được cả bằng script. **Phép đo 1, không phát gì vào cable:**

```bash
EXE="src/LiveTranslate/bin/Debug/net8.0-windows10.0.19041.0/LiveTranslate.exe"
"$EXE" --probe "CABLE Input" 12
cat "src/LiveTranslate/bin/Debug/net8.0-windows10.0.19041.0/probe-result.txt"
```

Expected trong `probe-result.txt`:
- Định dạng: `32 bit IEEFloat: 48000Hz 2 channels`
- Byte bắt được: **khoảng 4.600.000** — tức ~384.000 B/s, dòng chảy liên tục
- Biên độ đỉnh: **0,0000**

Đây chính là phát hiện của spec §2.1: VB-CABLE bơm silence ở full rate kể cả khi rảnh. Nếu
byte bằng 0 thì thiết bị sai hoặc trình điều khiển hỏng — **dừng lại, đừng đi tiếp**.

**Phép đo 2, phát bất cứ thứ gì vào `CABLE Input`** (Settings → System → Sound → Volume mixer,
đặt output của một trình duyệt đang phát video sang `CABLE Input`), rồi chạy lại lệnh trên.

Expected: byte tương đương, nhưng **biên độ đỉnh > 0** (spike đo được 0,9699 với TTS).

Hai phép đo này cùng nhau chứng minh đường capture chạy và cổng năng lượng sẽ có tín hiệu để
phân biệt.

- [ ] **Step 7: Commit**

```bash
git add -A -- src tests docs VirtualMicTts.sln
git commit -m "feat: tang am thanh, hai giao dien va hai hien thuc

IAudioChunkSource/IAudioSink la ngoai le co chu y voi nguyen tac khong tao giao
dien cho mot hien thuc: hien thuc thu hai (micro that + CABLE-A cho chieu dich
nguoc) da biet chac se co va da biet hinh dang. Xem spec 3.7 va 10.

LoopbackSource dung ReadFully=true CO Y: MediaFoundationTransform dong bang vinh
vien o end-of-stream neu nguon tra 0 mot lan. He qua la buffer khong chan nhip
duoc, viec do la cua WirePacer.

Khong unit-test tang nay: test WasapiLoopbackCapture that chi la test NAudio va
driver am thanh cua may. Thay vao do co --probe de do tai cho.

Co-Authored-By: Claude Opus 5 (1M context) <noreply@anthropic.com>"
```

---

### Task 7: `LiveSession` — một phiên WebSocket

Bọc `ClientWebSocket` thành một phiên có vòng đời rõ ràng. Ba điều task này phải làm đúng, cả
ba đều là bài học từ spike:

1. **Xác thực bằng `?key=`, và KHÔNG đoán dạng key theo tiền tố.** AI Studio phát cả key
   `AIza…` lẫn `AQ.A…`. Đoán theo tiền tố rồi đẩy key dạng thứ hai vào `?access_token=` thì ăn
   `1008 — Method doesn't allow unregistered callers`, và mất cả buổi để tìm ra.
2. **Đóng bằng `CloseOutputAsync`.** Xem Sai lệch có chủ ý số 3 ở đầu tài liệu.
3. **Một frame hỏng không được giết cả phiên họp.** `LiveMessages.Parse` ném; chỗ này bắt, ghi
   chẩn đoán, và đi tiếp.

**Files:**
- Create: `src/LiveTranslate/Net/LiveSession.cs`
- Test: `tests/LiveTranslate.Tests/LiveSessionUrlTests.cs`

**Interfaces:**
- Consumes: `LiveTranslate.Core.LiveMessages` và `ServerEvent` (Task 4).
- Produces:
  - `LiveTranslate.Net.LiveSession` — `static string BuildUrl(string apiKey)`,
    `static Task<LiveSession> OpenAsync(string apiKey, string setupJson, Action<string> log, CancellationToken ct)`,
    `Task SendAudioAsync(byte[] pcm16, int count, CancellationToken ct)`,
    `IAsyncEnumerable<ServerEvent> ReceiveAsync(CancellationToken ct)`,
    `Task CloseAsync(CancellationToken ct)`,
    `WebSocketState State`, `string CloseReason`, `ValueTask DisposeAsync()`

- [ ] **Step 1: Viết test đỏ cho phần thuần của `LiveSession`**

Chỉ dựng URL là test được mà không cần mạng — nhưng đó lại đúng chỗ đã mất một buổi, nên nó
đáng được khoá.

Create `tests/LiveTranslate.Tests/LiveSessionUrlTests.cs`:

```csharp
using LiveTranslate.Net;

namespace LiveTranslate.Tests;

public class LiveSessionUrlTests
{
    [Fact]
    public void Dung_dung_endpoint_BidiGenerateContent_cua_v1beta()
    {
        Assert.StartsWith(
            "wss://generativelanguage.googleapis.com/ws/"
            + "google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent",
            LiveSession.BuildUrl("k"));
    }

    [Fact]
    public void Key_dang_AIza_di_qua_tham_so_key()
    {
        Assert.Contains("?key=AIzaABC", LiveSession.BuildUrl("AIzaABC"));
    }

    [Fact]
    public void Key_dang_AQ_cung_di_qua_tham_so_key()
    {
        // AI Studio phát cả hai dạng. Đoán dạng key theo tiền tố rồi đẩy dạng này vào
        // ?access_token= sẽ ăn 1008 "unregistered caller" — đã mất một buổi vì đúng chỗ này.
        Assert.Contains("?key=AQ.ABC", LiveSession.BuildUrl("AQ.ABC"));
    }

    [Fact]
    public void Khong_bao_gio_dung_access_token()
    {
        Assert.DoesNotContain("access_token", LiveSession.BuildUrl("AQ.ABC"));
    }

    [Fact]
    public void Key_co_ky_tu_dac_biet_duoc_escape()
    {
        Assert.Contains("a%2Bb", LiveSession.BuildUrl("a+b"));
    }
}
```

- [ ] **Step 2: Chạy test, xác nhận đỏ**

```bash
dotnet test tests/LiveTranslate.Tests --nologo -v q
```

Expected: FAIL — `The type or namespace name 'LiveSession' could not be found`.

- [ ] **Step 3: Hiện thực `LiveSession`**

Create `src/LiveTranslate/Net/LiveSession.cs`:

```csharp
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using LiveTranslate.Core;

namespace LiveTranslate.Net;

/// <summary>Một phiên WebSocket tới Gemini Live API.</summary>
public sealed class LiveSession : IAsyncDisposable
{
    private const string Endpoint =
        "wss://generativelanguage.googleapis.com/ws/"
        + "google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";

    private const int ReceiveBufferBytes = 64 * 1024;

    private readonly ClientWebSocket _ws;
    private readonly Action<string> _log;

    private LiveSession(ClientWebSocket ws, Action<string> log)
    {
        _ws = ws;
        _log = log;
    }

    /// <summary>
    /// API key luôn đi qua <c>?key=</c>.
    /// </summary>
    /// <remarks>
    /// KHÔNG đoán dạng key theo tiền tố: AI Studio phát cả key dạng <c>AIza…</c> lẫn dạng
    /// <c>AQ.A…</c>. Đẩy dạng thứ hai vào <c>?access_token=</c> thì server trả
    /// <c>1008 — Method doesn't allow unregistered callers</c>. <c>?access_token=</c> chỉ
    /// dành cho ephemeral token, thứ app này không dùng.
    /// </remarks>
    public static string BuildUrl(string apiKey) => $"{Endpoint}?key={Uri.EscapeDataString(apiKey)}";

    public WebSocketState State => _ws.State;

    public string CloseReason =>
        $"{(int?)_ws.CloseStatus} {_ws.CloseStatus} — {_ws.CloseStatusDescription}";

    public static async Task<LiveSession> OpenAsync(
        string apiKey, string setupJson, Action<string> log, CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri(BuildUrl(apiKey)), ct).ConfigureAwait(false);

        var session = new LiveSession(ws, log);
        await session.SendTextAsync(setupJson, ct).ConfigureAwait(false);
        return session;
    }

    public Task SendAudioAsync(byte[] pcm16, int count, CancellationToken ct) =>
        SendTextAsync(LiveMessages.AudioChunk(pcm16, count), ct);

    public async IAsyncEnumerable<ServerEvent> ReceiveAsync(
        [EnumeratorCancellation] CancellationToken ct)
    {
        var frame = new byte[ReceiveBufferBytes];
        using var accumulator = new MemoryStream();

        while (_ws.State == WebSocketState.Open)
        {
            WebSocketReceiveResult received;
            try
            {
                received = await _ws.ReceiveAsync(frame, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
            catch (WebSocketException ex)
            {
                _log($"WebSocket lỗi khi nhận: {ex.Message}");
                yield break;
            }

            if (received.MessageType == WebSocketMessageType.Close)
            {
                // Im lặng ở đây là cách nhanh nhất để mất cả buổi: lỗi xác thực và lỗi hình
                // dạng setup đều hiện ra dưới dạng close frame, không phải exception.
                _log($"Server đóng phiên: {CloseReason}");
                yield break;
            }

            accumulator.Write(frame, 0, received.Count);
            if (!received.EndOfMessage) continue;   // một tin nhắn có thể bị cắt qua nhiều frame

            var text = Encoding.UTF8.GetString(accumulator.ToArray());
            accumulator.SetLength(0);

            ServerEvent parsed;
            try
            {
                parsed = LiveMessages.Parse(text);
            }
            catch (JsonException ex)
            {
                // Một frame hỏng không được giết cả phiên họp. LiveMessages.Parse nói thật về
                // dữ liệu hỏng; quyết định đi tiếp là của chỗ này.
                _log($"Bỏ qua một frame không đọc được: {ex.Message}");
                continue;
            }

            yield return parsed;
        }
    }

    /// <summary>
    /// Gửi frame đóng rồi trả về ngay, không chờ peer.
    /// </summary>
    /// <remarks>
    /// <c>CloseOutputAsync</c> chứ KHÔNG phải <c>CloseAsync</c>: <c>CloseAsync</c> chờ peer trả
    /// lời, mà câu trả lời chỉ đến qua vòng nhận — chờ nó trong khi vòng nhận đang chờ mình là
    /// khoá chéo. Ở đây vòng nhận sẽ thấy frame Close và tự kết thúc. Spike đã mắc đúng lỗi
    /// này và treo 4 phút.
    /// </remarks>
    public async Task CloseAsync(CancellationToken ct)
    {
        if (_ws.State != WebSocketState.Open) return;

        try
        {
            await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "xong", ct)
                     .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // Phiên đang chết dở thì cũng chẳng còn gì để đóng cho tử tế.
            _log($"Không đóng được phiên cho tử tế: {ex.Message}");
        }
    }

    private async Task SendTextAsync(string json, CancellationToken ct) =>
        await _ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text,
                            endOfMessage: true, ct).ConfigureAwait(false);

    public async ValueTask DisposeAsync()
    {
        await CloseAsync(CancellationToken.None).ConfigureAwait(false);
        _ws.Dispose();
    }
}
```

- [ ] **Step 4: Chạy toàn bộ test, xác nhận xanh**

```bash
dotnet test --nologo -v q
```

Expected: `Failed: 0`. Tổng test = **235 + 5 = 240**.

- [ ] **Step 5: Commit**

```bash
git add -A -- src tests docs VirtualMicTts.sln
git commit -m "feat: LiveSession, mot phien WebSocket toi Gemini Live

Ba diem deu la bai hoc tu spike:
- ?key= luon luon, KHONG doan dang key theo tien to: AI Studio phat ca AIza...
  lan AQ.A..., day dang thu hai vao ?access_token= thi an 1008
- CloseOutputAsync chu khong phai CloseAsync: CloseAsync cho peer tra loi ma
  cau tra loi chi den qua vong nhan, cho trong khi vong nhan dang cho minh la
  khoa cheo. Spike da treo 4 phut vi dung cho nay
- mot frame hong khong duoc giet ca phien hop: Parse nem, cho nay bat va di tiep

Close frame duoc ghi log kem ly do: loi xac thuc va loi hinh dang setup deu hien
ra duoi dang close frame chu khong phai exception.

Co-Authored-By: Claude Opus 5 (1M context) <noreply@anthropic.com>"
```

---

### Task 8: `ReconnectPolicy`, `TranscriptLog` và `TranslateEngine`

`TranslateEngine` là chỗ mọi thứ gặp nhau, và nó **cố tình không có quyết định nào của riêng
mình**: nhịp thuộc `WirePacer`, lọc thuộc `EnergyGate`, xoay phiên thuộc `SessionClock`, giao
thức thuộc `LiveMessages`, và nối lại thuộc `ReconnectPolicy` mà task này thêm vào. Nhờ vậy
engine chỉ là dây nối và không cần unit-test — đúng như spec §8 đã định.

`ReconnectPolicy` mang một luật không được phép sai: **hết quota thì DỪNG HẲN**. Nối lại vòng
lặp khi đã `1011 Resource exhausted` chỉ đốt thêm phần quota còn lại và làm người dùng mất cả
buổi mà không hiểu tại sao.

**Files:**
- Create: `src/LiveTranslate/Core/ReconnectPolicy.cs`
- Create: `src/LiveTranslate/TranscriptLog.cs`
- Create: `src/LiveTranslate/TranslateEngine.cs`
- Test: `tests/LiveTranslate.Tests/ReconnectPolicyTests.cs`
- Test: `tests/LiveTranslate.Tests/TranscriptLogTests.cs`

**Interfaces:**
- Consumes: `EnergyGate`, `WirePacer`, `SessionClock`, `LiveMessages`, `ServerEvent` (Task 3, 4);
  `AppSettings` (Task 5); `IAudioChunkSource`, `IAudioSink` (Task 6); `LiveSession` (Task 7).
- Produces:
  - `LiveTranslate.Core.ReconnectPolicy` — `const int MaxConsecutiveFailures = 5`,
    `static bool IsFatal(string closeReason)`, `void Reset()`, `bool ShouldRetry(string closeReason)`,
    `int ConsecutiveFailures`
  - `LiveTranslate.TranscriptLog` — `static string FileNameFor(DateTime)`,
    `static TranscriptLog Create(string directory, DateTime now)`, `string Path`,
    `void Line(string text)`, `IDisposable`
  - `LiveTranslate.TranslateEngine` — `TranslateEngine(AppSettings, IAudioChunkSource, IAudioSink, TranscriptLog, Action<string>)`,
    `Task RunAsync(CancellationToken ct)`

- [ ] **Step 1: Viết test đỏ cho `ReconnectPolicy` và `TranscriptLog`**

Create `tests/LiveTranslate.Tests/ReconnectPolicyTests.cs`:

```csharp
using LiveTranslate.Core;

namespace LiveTranslate.Tests;

public class ReconnectPolicyTests
{
    [Fact]
    public void Het_quota_thi_dung_han_khong_noi_lai()
    {
        // Luật quan trọng nhất của lớp này. Nối lại vòng lặp khi đã hết quota chỉ đốt thêm
        // phần còn lại và làm người dùng mất cả buổi mà không hiểu tại sao.
        var policy = new ReconnectPolicy();
        Assert.False(policy.ShouldRetry("1011 InternalServerError — Resource has been exhausted"));
    }

    [Fact]
    public void Nhan_ra_het_quota_qua_ma_1011()
    {
        Assert.True(ReconnectPolicy.IsFatal("1011 InternalServerError — bat ky"));
    }

    [Fact]
    public void Nhan_ra_het_quota_qua_chu_exhausted_du_ma_khac()
    {
        Assert.True(ReconnectPolicy.IsFatal("1008 PolicyViolation — quota exhausted"));
    }

    [Fact]
    public void Loi_thoang_qua_thi_van_thu_lai()
    {
        var policy = new ReconnectPolicy();
        Assert.True(policy.ShouldRetry("mat mang"));
    }

    [Fact]
    public void Hong_lien_tiep_qua_han_thi_bo_cuoc()
    {
        var policy = new ReconnectPolicy();
        for (var i = 1; i < ReconnectPolicy.MaxConsecutiveFailures; i++)
            Assert.True(policy.ShouldRetry("mat mang"));

        Assert.False(policy.ShouldRetry("mat mang"));
    }

    [Fact]
    public void Mo_duoc_mot_phien_thi_xoa_bo_dem_hong()
    {
        // Cuộc họp một tiếng có thể rớt mạng vài lần rải rác. Chỉ hỏng LIÊN TIẾP mới đáng bỏ cuộc.
        var policy = new ReconnectPolicy();
        for (var i = 1; i < ReconnectPolicy.MaxConsecutiveFailures; i++)
            policy.ShouldRetry("mat mang");

        policy.Reset();

        Assert.Equal(0, policy.ConsecutiveFailures);
        Assert.True(policy.ShouldRetry("mat mang"));
    }

    [Fact]
    public void Ly_do_rong_khong_lam_sap_chinh_sach()
    {
        var policy = new ReconnectPolicy();
        Assert.True(policy.ShouldRetry(""));
        Assert.False(ReconnectPolicy.IsFatal(""));
    }
}
```

Create `tests/LiveTranslate.Tests/TranscriptLogTests.cs`:

```csharp
using LiveTranslate;

namespace LiveTranslate.Tests;

public class TranscriptLogTests
{
    [Fact]
    public void Ten_file_theo_thoi_diem_mo_phien()
    {
        var at = new DateTime(2026, 9, 11, 15, 34, 52, DateTimeKind.Local);
        Assert.Equal("2026-09-11_153452.log", TranscriptLog.FileNameFor(at));
    }

    [Fact]
    public void Ten_file_dem_du_chu_so()
    {
        var at = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local);
        Assert.Equal("2026-01-02_030405.log", TranscriptLog.FileNameFor(at));
    }

    [Fact]
    public void Ghi_duoc_va_doc_lai_duoc()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path;
            using (var log = TranscriptLog.Create(dir, new DateTime(2026, 9, 11, 1, 2, 3)))
            {
                path = log.Path;
                log.Line("dòng có dấu tiếng Việt");
            }

            Assert.Contains("dòng có dấu tiếng Việt", File.ReadAllText(path));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
```

- [ ] **Step 2: Chạy test, xác nhận đỏ**

```bash
dotnet test tests/LiveTranslate.Tests --nologo -v q
```

Expected: FAIL — `The type or namespace name 'ReconnectPolicy' could not be found`.

- [ ] **Step 3: Hiện thực `ReconnectPolicy`**

Create `src/LiveTranslate/Core/ReconnectPolicy.cs`:

```csharp
namespace LiveTranslate.Core;

/// <summary>Có nên mở lại phiên sau khi một phiên kết thúc ngoài ý muốn hay không.</summary>
public sealed class ReconnectPolicy
{
    /// <summary>
    /// Cuộc họp một tiếng có thể rớt mạng vài lần rải rác, nên chỉ đếm hỏng LIÊN TIẾP.
    /// </summary>
    public const int MaxConsecutiveFailures = 5;

    private int _failures;

    public int ConsecutiveFailures => _failures;

    /// <summary>
    /// Hết quota là lỗi không cứu được bằng cách thử lại.
    /// </summary>
    /// <remarks>
    /// Đo được trên spike: gửi vượt tốc real-time dẫn tới <c>1011 Resource has been exhausted</c>.
    /// Nối lại vòng lặp ở trạng thái đó chỉ đốt nốt phần quota còn lại, và người dùng mất cả
    /// buổi họp mà không hiểu tại sao. Thà dừng hẳn và nói thẳng.
    /// </remarks>
    public static bool IsFatal(string closeReason) =>
        closeReason.Contains("1011", StringComparison.Ordinal)
        || closeReason.Contains("exhausted", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Gọi khi server đã CHẤP NHẬN cấu hình (<c>setupComplete</c>), không phải khi vừa bắt tay xong.
    /// </summary>
    /// <remarks>
    /// Bắt tay WebSocket thành công mới chỉ chứng minh mạng thông. Xoá bộ đếm ngay lúc đó thì
    /// một lỗi giao thức dai dẳng — như <c>1007 InvalidPayloadData</c> đã gặp thật ở spike khi
    /// đặt sai chỗ hai trường transcription — sẽ mở được phiên rồi đóng ngay mỗi vòng, bộ đếm
    /// về 0 mỗi vòng, và app nối lại vô hạn mà không bao giờ báo cho người dùng biết là hỏng.
    /// </remarks>
    public void Reset() => _failures = 0;

    public bool ShouldRetry(string closeReason)
    {
        if (IsFatal(closeReason)) return false;
        return ++_failures < MaxConsecutiveFailures;
    }
}
```

- [ ] **Step 4: Hiện thực `TranscriptLog`**

Create `src/LiveTranslate/TranscriptLog.cs`:

```csharp
using System.Globalization;
using System.Text;

namespace LiveTranslate;

/// <summary>
/// Ghi transcript gốc và transcript dịch ra file, một file mỗi lần bật.
/// </summary>
/// <remarks>
/// API trả hai transcript này miễn phí cùng audio. Chúng là phương tiện chẩn đoán duy nhất
/// tách bạch được "không nghe thấy gì" với "không dịch được" — bỏ chúng đi là mù.
/// </remarks>
public sealed class TranscriptLog : IDisposable
{
    private readonly StreamWriter _writer;
    private readonly object _gate = new();
    private bool _disposed;

    private TranscriptLog(string path, StreamWriter writer)
    {
        Path = path;
        _writer = writer;
    }

    public string Path { get; }

    public static string FileNameFor(DateTime at) =>
        at.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture) + ".log";

    public static TranscriptLog Create(string directory, DateTime now)
    {
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, FileNameFor(now));

        // UTF-8 tường minh: transcript là tiếng Việt có dấu, và codepage mặc định của Windows
        // sẽ biến chúng thành cháo chữ.
        var writer = new StreamWriter(path, append: true, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true))
        {
            AutoFlush = true,   // app có thể bị tắt đột ngột; log mất là mất chẩn đoán
        };

        return new TranscriptLog(path, writer);
    }

    /// <summary>Ghi từ nhiều thread: vòng nhận và vòng gửi cùng gọi.</summary>
    public void Line(string text)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _writer.WriteLine(text);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _writer.Dispose();
        }
    }
}
```

- [ ] **Step 5: Chạy test, xác nhận xanh**

```bash
dotnet test --nologo -v q
```

Expected: `Failed: 0`. Tổng test = **240 + 7 + 3 = 250**.

- [ ] **Step 6: Hiện thực `TranslateEngine`**

Create `src/LiveTranslate/TranslateEngine.cs`:

```csharp
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using LiveTranslate.Audio;
using LiveTranslate.Config;
using LiveTranslate.Core;
using LiveTranslate.Net;

namespace LiveTranslate;

/// <summary>
/// Nối mọi thứ lại: bắt tiếng, lọc, đặt nhịp, gửi, nhận, phát, xoay phiên.
/// </summary>
/// <remarks>
/// Lớp này CỐ Ý không có quyết định nào của riêng nó — nhịp ở <see cref="WirePacer"/>, lọc ở
/// <see cref="EnergyGate"/>, xoay phiên ở <see cref="SessionClock"/>, giao thức ở
/// <see cref="LiveMessages"/>, nối lại ở <see cref="ReconnectPolicy"/>. Tất cả những chỗ đó
/// đều được test kín. Nhờ vậy chỗ này chỉ là dây nối, và dây nối thì kiểm bằng chạy thật.
/// </remarks>
public sealed class TranslateEngine
{
    private readonly AppSettings _settings;
    private readonly IAudioChunkSource _source;
    private readonly IAudioSink _sink;
    private readonly TranscriptLog _log;
    private readonly Action<string> _status;

    private readonly object _handleGate = new();
    private string? _resumeHandle;

    public TranslateEngine(AppSettings settings, IAudioChunkSource source, IAudioSink sink,
                           TranscriptLog log, Action<string> status)
    {
        _settings = settings;
        _source = source;
        _sink = sink;
        _log = log;
        _status = status;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var clock = new SessionClock(TimeSpan.FromSeconds(_settings.RotateAfterSeconds));
        var gate = new EnergyGate(_settings.GateThreshold,
                                  TimeSpan.FromMilliseconds(_settings.GateHangoverMs));
        var pacer = new WirePacer();
        var policy = new ReconnectPolicy();
        var chunk = new byte[LiveMessages.ChunkBytes];
        var stopwatch = Stopwatch.StartNew();

        try
        {
            // Start() nằm TRONG try: nếu _sink.Start() ném mà _source.Start() đã chạy xong thì
            // không có finally nào gọi Stop(), và CABLE Input cứ thế ghi âm mãi sau khi app đã
            // bỏ cuộc. NAudio ném MmException khi thiết bị bận — không phải giả thuyết.
            // Stop() trên thứ chưa Start() là vô hại ở NAudio (cả hai đều kiểm trạng thái trước).
            _source.Start();
            _sink.Start();
            Log(stopwatch, $"bắt {_source.DeviceName} → phát {_sink.DeviceName}");

            while (!ct.IsCancellationRequested)
            {
                LiveSession session;
                try
                {
                    session = await LiveSession.OpenAsync(
                        _settings.ApiKey,
                        LiveMessages.Setup(_settings.TargetLanguageCode,
                                           _settings.EchoTargetLanguage,
                                           ReadHandle()),
                        line => Log(stopwatch, line),
                        ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (!policy.ShouldRetry(ex.Message))
                    {
                        Fail(stopwatch, $"không mở được phiên: {ex.Message}");
                        return;
                    }
                    Log(stopwatch, $"mở phiên hỏng, thử lại: {ex.Message}");
                    await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                    continue;
                }

                clock.SessionOpened(stopwatch.Elapsed);
                _status("Đang dịch");

                var receiving = PumpReceiveAsync(session, clock, policy, stopwatch, ct);
                await PumpSendAsync(session, clock, gate, pacer, chunk, stopwatch, ct)
                    .ConfigureAwait(false);

                // Đóng TRƯỚC, chờ vòng nhận SAU. CloseOutputAsync trả về ngay nên vòng nhận
                // nhận được frame Close và tự kết thúc — xem remarks của LiveSession.CloseAsync.
                await session.CloseAsync(CancellationToken.None).ConfigureAwait(false);
                try
                {
                    await receiving.WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None)
                                   .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Hết 2 giây mà vòng nhận chưa dứt (server im), hoặc nó hỏng vì lý do khác.
                    // Cả hai đều KHÔNG được giết cả buổi họp: bỏ nó lại rồi đi tiếp xuống phần
                    // xoay phiên / nối lại ngay dưới.
                    //
                    // Không bắt ở đây thì TimeoutException trồi thẳng ra khỏi RunAsync, vì khối
                    // catch ngoài cùng chỉ bắt OperationCanceledException. Mà đường này chạy ở
                    // MỖI lần xoay phiên — 510 giây một lần, mỗi buổi họp hàng chục lần.
                    Log(stopwatch, $"vòng nhận không dứt gọn: {ex.Message}");
                }

                var reason = session.CloseReason;
                await session.DisposeAsync().ConfigureAwait(false);

                if (ct.IsCancellationRequested) break;

                if (clock.ShouldRotate(stopwatch.Elapsed))
                {
                    Log(stopwatch, "xoay sang phiên mới");
                    continue;
                }

                if (!policy.ShouldRetry(reason))
                {
                    Fail(stopwatch, ReconnectPolicy.IsFatal(reason)
                        ? "hết quota, đã dừng. Kiểm tra hạn mức của API key."
                        : $"nối lại thất bại {ReconnectPolicy.MaxConsecutiveFailures} lần liên tiếp, đã dừng.");
                    return;
                }

                Log(stopwatch, $"phiên đứt ({reason}), nối lại");
                await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Người dùng bấm Tắt dịch. Đây là đường thoát bình thường, không phải lỗi.
        }
        finally
        {
            _source.Stop();
            _sink.Stop();
            _status("Đã tắt");
        }
    }

    private async Task PumpSendAsync(LiveSession session, SessionClock clock, EnergyGate gate,
                                     WirePacer pacer, byte[] chunk, Stopwatch stopwatch,
                                     CancellationToken ct)
    {
        while (!ct.IsCancellationRequested
               && session.State == WebSocketState.Open
               && !clock.ShouldRotate(stopwatch.Elapsed))
        {
            // Đồng hồ thực, KHÔNG phải mức đầy của buffer. Xem remarks của WirePacer.
            if (!pacer.MayProduce(stopwatch.Elapsed))
            {
                await Task.Delay(10, ct).ConfigureAwait(false);
                continue;
            }

            var read = _source.Read(chunk);
            if (read <= 0)
            {
                await Task.Delay(10, ct).ConfigureAwait(false);
                continue;
            }

            // Ghi nhận đã sản xuất dù có gửi hay không: byte bị cổng chặn vẫn tiêu thụ thời
            // gian thực, nên vẫn phải trừ vào ngân sách.
            pacer.Produced(read);

            if (!gate.ShouldSend(chunk.AsSpan(0, read), stopwatch.Elapsed)) continue;

            try
            {
                await session.SendAudioAsync(chunk, read, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log(stopwatch, $"gửi hỏng: {ex.Message}");
                return;
            }
        }
    }

    private async Task PumpReceiveAsync(LiveSession session, SessionClock clock,
                                        ReconnectPolicy policy, Stopwatch stopwatch,
                                        CancellationToken ct)
    {
        await foreach (var ev in session.ReceiveAsync(ct).ConfigureAwait(false))
        {
            if (ev.SetupComplete)
            {
                // Xoá bộ đếm hỏng Ở ĐÂY chứ không phải lúc bắt tay xong: bắt tay thành công mới
                // chỉ chứng minh mạng thông, còn setupComplete mới chứng minh server CHẤP NHẬN
                // cấu hình của ta. Xoá sớm thì một lỗi giao thức dai dẳng — như 1007
                // InvalidPayloadData đã gặp thật ở spike — sẽ đưa bộ đếm về 0 mỗi vòng và app
                // nối lại vô hạn, người dùng không bao giờ được báo là hỏng.
                policy.Reset();
                Log(stopwatch, "phiên sẵn sàng");
            }

            if (ev.GoAwayTimeLeft is not null)
            {
                // Lưới an toàn. Ở cấu hình mặc định ta đã xoay ở 510s nên không bao giờ tới đây.
                Log(stopwatch, $"goAway (timeLeft={ev.GoAwayTimeLeft}) — xoay phiên sớm");
                clock.GoAwayReceived();
            }

            if (ev.ResumptionHandle is not null) WriteHandle(ev.ResumptionHandle);

            if (ev.Audio is not null) _sink.Write(ev.Audio);

            if (ev.InputTranscript is not null)
                Log(stopwatch, $"GỐC  [{ev.InputLanguage ?? "?"}] {ev.InputTranscript}");

            if (ev.OutputTranscript is not null)
                Log(stopwatch, $"DỊCH {ev.OutputTranscript}");
        }
    }

    // Handle được ghi từ vòng nhận và đọc từ vòng mở phiên — hai thread khác nhau.
    private string? ReadHandle() { lock (_handleGate) return _resumeHandle; }
    private void WriteHandle(string value) { lock (_handleGate) _resumeHandle = value; }

    private void Log(Stopwatch stopwatch, string text) =>
        _log.Line(string.Format(CultureInfo.InvariantCulture,
                                "[{0,8:N1}s] {1}", stopwatch.Elapsed.TotalSeconds, text));

    private void Fail(Stopwatch stopwatch, string text)
    {
        Log(stopwatch, text);
        _status("Lỗi: " + text);
    }
}
```

- [ ] **Step 7: Build, chạy lại toàn bộ test**

```bash
dotnet build --nologo -v q && dotnet test --nologo -v q
```

Expected: 0 error, 0 warning, `Failed: 0`, tổng **250**.

- [ ] **Step 8: Commit**

```bash
git add -A -- src tests docs VirtualMicTts.sln
git commit -m "feat: ReconnectPolicy, TranscriptLog va TranslateEngine

ReconnectPolicy: het quota (1011 / exhausted) thi DUNG HAN. Noi lai vong lap o
trang thai do chi dot not phan quota con lai. Chi dem hong LIEN TIEP vi cuoc hop
mot tieng co the rot mang vai lan rai rac.

TranslateEngine co y khong co quyet dinh nao cua rieng no: nhip o WirePacer, loc
o EnergyGate, xoay phien o SessionClock, giao thuc o LiveMessages, noi lai o
ReconnectPolicy. Tat ca deu duoc test kin, nen day noi thi kiem bang chay that.

Byte bi cong chan van duoc tinh vao ngan sach nhip: chung van tieu thu thoi gian
thuc.

Co-Authored-By: Claude Opus 5 (1M context) <noreply@anthropic.com>"
```

---

### Task 9: `TrayApp` và nối dây

> **Task này KHÔNG chạy `LiveTranslate.exe`.** Sau khi nối dây, `Main` gọi `Application.Run()`
> và tiến trình sống cho tới khi có người bấm **Thoát** ở khay hệ thống — chạy nó trong một
> quy trình tự động là treo vĩnh viễn. Ba phép kiểm tay bằng hộp thoại đã chuyển sang Task 10
> Step 1, nơi có người thật ngồi bấm. Task này dừng ở build + test + commit.

Vỏ ngoài. Hai phép kiểm ở đây không được bỏ, vì chúng chặn hai cách hỏng mà người dùng sẽ
không tự chẩn đoán được:

1. **Hai thiết bị sau khi phân giải phải khác nhau.** Task 5 đã kiểm hai *chuỗi khớp*, nhưng
   hai chuỗi khác nhau vẫn có thể phân giải về cùng một thiết bị tuỳ máy. Phép kiểm thật chỉ
   làm được sau khi đã tra ra thiết bị.
2. **Không tìm thấy thiết bị thì báo kèm danh sách đang có**, không im lặng và **không tự chọn
   bừa thiết bị khác** — đổ bản dịch ra loa ngoài giữa cuộc họp là hỏng theo cách tệ nhất.

**Files:**
- Create: `src/LiveTranslate/TrayApp.cs`
- Modify: `src/LiveTranslate/Program.cs`

**Interfaces:**
- Consumes: toàn bộ Task 5–8.
- Produces: `LiveTranslate.TrayApp` — `TrayApp(string settingsPath)`, `IDisposable`.

- [ ] **Step 1: Viết `TrayApp`**

Create `src/LiveTranslate/TrayApp.cs`:

```csharp
using LiveTranslate.Audio;
using LiveTranslate.Config;
using NAudio.CoreAudioApi;

namespace LiveTranslate;

public sealed class TrayApp : IDisposable
{
    private const string Title = "LiveTranslate";

    private readonly string _settingsPath;
    private readonly string _logDirectory;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _toggle;

    /// <summary>Control ẩn chỉ để marshal lời gọi từ thread engine về thread UI.</summary>
    private readonly Control _marshaller = new();

    private AppSettings _settings;
    private CancellationTokenSource? _cancel;
    private Task? _running;
    private TranscriptLog? _log;
    private LoopbackSource? _source;
    private TranslateStreamPlayer? _sink;
    private bool _disposed;

    public TrayApp(string settingsPath)
    {
        _settingsPath = settingsPath;
        _logDirectory = Path.Combine(Path.GetDirectoryName(settingsPath) ?? ".", "logs");
        _settings = AppSettings.Default;

        // Buộc tạo handle NGAY, trên thread UI. Không có handle thì InvokeRequired trả false
        // và lời gọi từ thread engine sẽ đụng thẳng vào UI.
        _ = _marshaller.Handle;

        _toggle = new ToolStripMenuItem("Bật dịch", null, (_, _) => Toggle());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_toggle);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Kiểm tra thiết bị", null, (_, _) => CheckDevices()));
        menu.Items.Add(new ToolStripMenuItem("Mở thư mục log", null, (_, _) => OpenLogs()));
        menu.Items.Add(new ToolStripMenuItem("Tải lại cấu hình", null, (_, _) => Reload()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Thoát", null, (_, _) => Application.Exit()));

        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Visible = true,
            Text = Title,
            ContextMenuStrip = menu,
        };

        Reload();
    }

    private bool Running => _running is { IsCompleted: false };

    private void Toggle()
    {
        if (Running) Stop();
        else Start();
    }

    private void Start()
    {
        // Lần chạy trước có thể đã TỰ chết (TranslateEngine.Fail: hết quota, hoặc nối lại thất
        // bại đủ số lần) mà Finished chưa kịp chạy: Running thành false ngay khi Task hoàn tất,
        // còn Finished phải đi vòng qua thread UI. Bấm nút đúng trong khoảng hở đó mà không dọn
        // trước thì hai MMDevice, file log và CancellationTokenSource của lần cũ bị ghi đè mất
        // tham chiếu — không ai dispose chúng nữa cho tới khi tắt app.
        Cleanup();
        _toggle.Text = "Bật dịch";

        var error = SettingsValidator.ValidateBeforeStart(_settings);
        if (error is not null)
        {
            Warn(error);
            return;
        }

        using var enumerator = new MMDeviceEnumerator();

        var captureDevice = DeviceLookup.FindRender(enumerator, _settings.CaptureDeviceMatch);
        if (captureDevice is null)
        {
            Warn(NotFound(enumerator, "capture.deviceMatch", _settings.CaptureDeviceMatch));
            return;
        }

        var outputDevice = DeviceLookup.FindRender(enumerator, _settings.OutputDeviceMatch);
        if (outputDevice is null)
        {
            captureDevice.Dispose();
            Warn(NotFound(enumerator, "output.deviceMatch", _settings.OutputDeviceMatch));
            return;
        }

        // Task 5 kiểm hai CHUỖI khớp. Đây là phép kiểm thật: hai chuỗi khác nhau vẫn có thể
        // phân giải về cùng một thiết bị, và khi đó bản dịch tự quay vào đầu vào thành vòng lặp.
        if (string.Equals(captureDevice.FriendlyName, outputDevice.FriendlyName, StringComparison.Ordinal))
        {
            var name = captureDevice.FriendlyName;
            captureDevice.Dispose();
            outputDevice.Dispose();
            Warn($"Cả hai chuỗi khớp đều trỏ về \"{name}\".\n\n"
                 + "Bản dịch sẽ bị bắt lại rồi dịch tiếp, thành vòng lặp vô hạn. "
                 + "Sửa capture.deviceMatch hoặc output.deviceMatch trong settings.json.");
            return;
        }

        try
        {
            _source = new LoopbackSource(captureDevice);
            _sink = new TranslateStreamPlayer(outputDevice);
            _log = TranscriptLog.Create(_logDirectory, DateTime.Now);

            var engine = new TranslateEngine(_settings, _source, _sink, _log, SetStatus);
            _cancel = new CancellationTokenSource();
            _running = engine.RunAsync(_cancel.Token);
        }
        catch (Exception ex)
        {
            // Dựng thiết bị là code ĐỒNG BỘ chạy thẳng trong trình xử lý sự kiện của menu.
            // NAudio ném khi thiết bị đang bận hoặc vừa bị rút ra; không bắt ở đây thì ngoại lệ
            // rơi thẳng vào message loop của WinForms và sập cả app — thay vì một hộp thoại như
            // mọi đường từ chối khác ở trên.
            //
            // Thiết bị nào chưa kịp có lớp nào nhận quyền sở hữu thì phải tự trả lại ở đây.
            if (_source is null) captureDevice.Dispose();
            if (_sink is null) outputDevice.Dispose();
            Cleanup();
            Warn($"Không mở được thiết bị âm thanh.\n\n{ex.Message}");
            return;
        }

        // Engine có thể tự dừng mà KHÔNG ai bấm nút: hết quota, hoặc nối lại thất bại đủ số lần
        // (xem TranslateEngine.Fail). Khi đó Task kết thúc BÌNH THƯỜNG, không ném gì cả — nên nếu
        // không theo dõi ở đây thì menu vẫn ghi "Tắt dịch" trong khi đã chết, và nguồn/đích/log
        // không ai dọn. Task cũng có thể fault: RunAsync là async nên ngoại lệ đồng bộ bên trong
        // nó bị gói vào Task chứ không ném ra chỗ gọi. Cả hai trường hợp đều về Finished.
        var started = _running;
        _ = started.ContinueWith(
            t =>
            {
                if (_disposed) return;
                try { _marshaller.BeginInvoke(() => Finished(started, t)); }
                catch (ObjectDisposedException) { /* app đang thoát, không còn gì để cập nhật */ }
            },
            TaskScheduler.Default);

        _toggle.Text = "Tắt dịch";
        SetStatus("Đang dịch");
    }

    /// <summary>Một lần chạy tự kết thúc, không phải do người dùng bấm Tắt.</summary>
    private void Finished(Task started, Task done)
    {
        // Người dùng đã bấm Tắt rồi thì Stop() dọn xong và đặt _running = null. So sánh tham
        // chiếu chứ không chỉ kiểm null: một lần chạy cũ không được dọn nhầm lần chạy mới.
        if (!ReferenceEquals(_running, started)) return;

        if (done.Exception is not null)
            Warn($"Dịch đã dừng vì lỗi.\n\n{done.Exception.GetBaseException().Message}");

        Stop();
    }

    private void Stop()
    {
        _cancel?.Cancel();

        // Đợi có giới hạn: engine đang ở trong await mạng thì không nên treo cả UI vì nó.
        try { _running?.Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { /* huỷ giữa chừng là đường thoát bình thường */ }

        Cleanup();

        _toggle.Text = "Bật dịch";
        SetStatus("Đã tắt");
    }

    /// <summary>Trả lại mọi thứ một lần chạy đã mượn. Gọi được nhiều lần, gọi được khi chưa mượn gì.</summary>
    private void Cleanup()
    {
        _running = null;
        _cancel?.Dispose();
        _cancel = null;

        _source?.Dispose();
        _source = null;
        _sink?.Dispose();
        _sink = null;
        _log?.Dispose();
        _log = null;
    }

    private void Reload()
    {
        if (Running)
        {
            Warn("Đang dịch dở. Tắt dịch trước rồi mới tải lại cấu hình.");
            return;
        }

        try
        {
            _settings = SettingsLoader.Load(_settingsPath);
            SetStatus("Đã tải lại cấu hình");
        }
        catch (InvalidOperationException ex)
        {
            // Giữ nguyên cấu hình đang chạy được thay vì rơi về mặc định: mặc định có thể
            // trỏ sai thiết bị của máy này.
            Warn($"Không tải được cấu hình, giữ nguyên cấu hình cũ.\n\n{ex.Message}");
        }
    }

    private void CheckDevices()
    {
        using var enumerator = new MMDeviceEnumerator();
        var device = DeviceLookup.FindRender(enumerator, _settings.CaptureDeviceMatch);

        if (device is null)
        {
            Warn(NotFound(enumerator, "capture.deviceMatch", _settings.CaptureDeviceMatch));
            return;
        }

        var result = DeviceProbe.Measure(device, TimeSpan.FromSeconds(8));
        device.Dispose();

        MessageBox.Show(
            $"Thiết bị     : {result.DeviceName}\n"
            + $"Định dạng    : {result.Format}\n"
            + $"Byte bắt được: {result.Bytes:N0} trong 8 giây\n"
            + $"Biên độ đỉnh : {result.Peak:N4}\n\n"
            + "Byte bằng 0 nghĩa là không có dữ liệu nào vào — sai thiết bị.\n"
            + "Byte lớn mà biên độ 0,0000 nghĩa là có dòng chảy nhưng đang im lặng.",
            Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OpenLogs()
    {
        Directory.CreateDirectory(_logDirectory);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = _logDirectory,
            UseShellExecute = true,
        });
    }

    private static string NotFound(MMDeviceEnumerator enumerator, string key, string match) =>
        $"Không tìm thấy thiết bị nào khớp {key} = \"{match}\".\n\nMáy đang có:\n  "
        + string.Join("\n  ", DeviceLookup.ActiveRenderNames(enumerator))
        + "\n\nApp KHÔNG tự chọn thiết bị khác: đổ bản dịch ra loa ngoài giữa cuộc họp "
        + "là hỏng theo cách tệ nhất.";

    private void SetStatus(string text)
    {
        // Gọi được từ thread của engine, mà NotifyIcon.Text chỉ đụng được từ thread UI.
        // NotifyIcon không phải Control nên tự nó không marshal được — _marshaller là cách
        // chuẩn của WinForms để đưa lời gọi về đúng thread.
        if (_marshaller.InvokeRequired)
        {
            _marshaller.BeginInvoke(() => SetStatus(text));
            return;
        }

        // NotifyIcon.Text giới hạn 63 ký tự; dài hơn là ném ArgumentException.
        var full = $"{Title} — {text}";
        _icon.Text = full.Length <= 63 ? full : full[..63];
    }

    private void Warn(string message) =>
        MessageBox.Show(message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (Running) Stop();

        // Engine đã tự dừng mà Finished chưa kịp chạy thì Stop() ở trên không chạy, và nguồn/
        // đích/log vẫn còn treo đó. Cleanup() gọi được cả khi chẳng còn gì để dọn.
        Cleanup();

        _icon.Visible = false;
        _icon.Dispose();
        _marshaller.Dispose();
    }
}
```

- [ ] **Step 2: Nối `Program.cs`**

Modify `src/LiveTranslate/Program.cs` — thay phần `Main`, giữ nguyên `RunProbe`:

```csharp
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        if (args.Length > 0 && args[0] == "--probe")
        {
            RunProbe(args);
            return;
        }

        var settingsPath = Path.Combine(AppContext.BaseDirectory, "settings.json");
        using var tray = new TrayApp(settingsPath);
        Application.Run();
    }
```

Thêm `using System.IO;` nếu trình biên dịch đòi (ImplicitUsings thường đã có sẵn).

- [ ] **Step 3: Build và chạy lại toàn bộ test**

```bash
dotnet build --nologo -v q && dotnet test --nologo -v q
```

Expected: 0 error, 0 warning, `Failed: 0`, tổng **250**. Task này không thêm test — nó là vỏ UI.

- [ ] **Step 4: Commit**

```bash
git add -A -- src tests docs VirtualMicTts.sln
git commit -m "feat: TrayApp va noi day LiveTranslate

Hai phep kiem khong duoc bo:
- hai thiet bi SAU KHI phan giai phai khac nhau. Task 5 kiem hai chuoi khop,
  nhung hai chuoi khac nhau van co the tro ve cung mot thiet bi tuy may
- khong tim thay thiet bi thi bao kem danh sach dang co, va KHONG tu chon bua
  thiet bi khac: do ban dich ra loa ngoai giua cuoc hop la hong theo cach te nhat

Tai lai cau hinh that bai thi giu nguyen cau hinh cu, khong roi ve mac dinh:
mac dinh co the tro sai thiet bi cua may nay.

Co-Authored-By: Claude Opus 5 (1M context) <noreply@anthropic.com>"
```

---

### Task 10: Kiểm chứng đầu–cuối bằng tay

Không có test tự động nào chứng minh được thứ quan trọng nhất: **app sống sót qua mốc xoay
phiên mà không mất tiếng**. Mốc đó ở giây 510, nên phép kiểm bắt buộc dài hơn 10 phút.

**Files:** không sửa file nào. Task này chỉ chạy và quan sát.

- [ ] **Step 1: Kiểm tay ba đường từ chối**

Ba phép kiểm này vốn nằm ở cuối Task 9. Chúng phải chạy **trước** Step 2, vì phép kiểm thứ nhất
đòi `apiKey` còn **rỗng**, mà Step 2 là lúc điền key thật vào.

Chạy `LiveTranslate.exe`, biểu tượng hiện ở khay hệ thống. Kiểm ba hộp thoại từ chối **trước
khi** kiểm đường chạy đúng — đây là những chỗ người dùng sẽ gặp thật:

1. Với `settings.json` mặc định (apiKey rỗng) → bấm **Bật dịch**.
   Expected: hộp thoại nhắc `apiKey` và đường dẫn lấy key. Không crash.
2. Sửa `output.deviceMatch` thành `"Khong Co Thiet Bi Nao Ten The Nay"`, **Tải lại cấu hình**,
   rồi **Bật dịch**.
   Expected: hộp thoại liệt kê các thiết bị đang có.
3. Sửa `capture.deviceMatch` và `output.deviceMatch` thành cùng `"CABLE Input"`, **Tải lại cấu hình**.
   Expected: hộp thoại từ chối ngay lúc tải lại (Task 5 bắt ở tầng chuỗi), giữ nguyên cấu hình cũ.

Rồi **Kiểm tra thiết bị**: hộp thoại phải cho byte > 0 trên `CABLE Input`.

- [ ] **Step 2: Chuẩn bị**

1. Điền `apiKey` thật vào `settings.json` **trong thư mục output** (`bin/Debug/...`), **không
   phải** file trong `src/`. File trong `src/` đi vào git và phải giữ `apiKey` rỗng.
2. Đặt output của một trình duyệt đang phát video tiếng Anh sang `CABLE Input`
   (Settings → System → Sound → Volume mixer).
3. Tai nghe vẫn là thiết bị phát mặc định.

- [ ] **Step 3: Chạy 12 phút và quan sát**

Bật app, bấm **Bật dịch**, để chạy ít nhất **12 phút** (mốc xoay phiên là 510 giây ≈ 8,5 phút,
cần vượt qua nó và thấy phiên thứ hai chạy tiếp).

Trong lúc chạy, nghe tai nghe: phải có giọng tiếng Việt dịch nội dung video.

- [ ] **Step 4: Đọc log và đối chiếu bốn tiêu chí**

Mở **Mở thư mục log**, mở file mới nhất. Bốn tiêu chí nghiệm thu:

1. **Có cả `GỐC` lẫn `DỊCH`**, xen kẽ nhau. Chỉ có `GỐC` nghĩa là dịch hỏng; không có gì nghĩa
   là capture hỏng — hai bệnh khác hẳn nhau, và đây là lý do transcript được ghi lại.
2. **Có đúng một dòng `xoay sang phiên mới`** quanh giây 510.
3. **KHÔNG có dòng nào chứa `PolicyViolation`.** Đây là tiêu chí chặt nhất của cả kế hoạch:
   nó chứng minh ta đã chủ động đóng trước khi server kịp cảnh báo. Có `PolicyViolation` nghĩa
   là `rotateAfterSeconds` sai hoặc `CloseAsync` không chạy.
4. **KHÔNG có dòng `goAway`.** Ở cấu hình mặc định lưới an toàn không bao giờ phải kích hoạt.
   Có `goAway` mà vẫn xoay được thì app vẫn đúng, nhưng nghĩa là Google đã đổi mốc và
   `rotateAfterSeconds` cần đo lại.

```bash
grep -c "GỐC\|DỊCH" logs/*.log      # phải > 0
grep -c "xoay sang phiên mới" logs/*.log   # phải = 1
grep -c "PolicyViolation" logs/*.log       # phải = 0
grep -c "goAway" logs/*.log                # phải = 0
```

- [ ] **Step 5: Bấm Tắt dịch rồi Bật lại**

Expected: dừng trong vòng vài giây, không treo UI; bật lại tạo file log mới và dịch tiếp được.

- [ ] **Step 6: Ghi kết quả vào spec**

Modify `docs/superpowers/specs/2026-09-11-live-translate-design.md` — thêm vào cuối mục 2 một
tiểu mục ghi lại số đo của lần chạy thật này: thời lượng, số lần xoay phiên, có/không
`PolicyViolation`, và cảm nhận về độ trễ. Spec §2 là nơi chứa bằng chứng; lần chạy đầu tiên
của phần mềm thật thuộc về đó.

- [ ] **Step 7: Commit**

```bash
git add -A -- src tests docs VirtualMicTts.sln
git commit -m "docs: ghi ket qua kiem chung dau-cuoi vao spec

Chay that hon 12 phut, vuot moc xoay phien 510s. Bon tieu chi nghiem thu:
co ca GOC lan DICH, dung mot lan xoay phien, khong PolicyViolation, khong goAway.

Co-Authored-By: Claude Opus 5 (1M context) <noreply@anthropic.com>"
```

---

## Tự soát kế hoạch

**1. Phủ spec.** Đối chiếu từng mục của `2026-09-11-live-translate-design.md`:

| Spec | Task |
|---|---|
| §3.1 routing đảo chiều, hai endpoint phải khác nhau | Task 5 (kiểm chuỗi), Task 9 (kiểm thiết bị đã phân giải) |
| §3.2 tách thư viện dùng chung | Task 1 |
| §3.3 xoay phiên chủ động 510s | Task 3 `SessionClock`, Task 8 engine |
| §3.4 cổng năng lượng, ngưỡng là núm | Task 2 `EnergyGate`, Task 5 cấu hình |
| §3.5 nhịp theo đồng hồ thực | Task 3 `WirePacer`, Task 8 engine |
| §3.6 đóng WS đúng thứ tự | Task 7 (`CloseOutputAsync`, xem Sai lệch 3) |
| §3.7 hai giao diện khoét sẵn | Task 6 |
| §4 giao thức dây | Task 4 `LiveMessages`, Task 7 `BuildUrl` |
| §5.1 bốn lớp thuần | Task 2, 3, 4 (+ `ReconnectPolicy` ở Task 8) |
| §5.2 bốn lớp mỏng | Task 6, 7, 8 |
| §5.3 vỏ tray + Kiểm tra thiết bị | Task 9 (`DeviceProbe` từ Task 6) |
| §5.4 luồng dữ liệu + `TranscriptLog` | Task 8 |
| §6 cấu hình, từ chối hai deviceMatch trùng | Task 5 |
| §7 xử lý lỗi | Task 7 (frame hỏng), Task 8 (`ReconnectPolicy`, quota), Task 9 (thiếu key, thiếu thiết bị) |
| §8 kiểm thử | Task 2–5, 7, 8 unit; Task 6, 10 kiểm tay |
| §9 rủi ro còn lại | Task 10 tiêu chí 4 phát hiện được nếu Google đổi mốc |

Không có mục nào của spec không có task. Ngược lại, `ReconnectPolicy` là lớp thuần thứ năm mà
spec §5.1 không liệt kê — nó tách ra từ §7 để engine không còn quyết định nào của riêng mình.

**2. Quét placeholder.** Không có "TBD", "TODO", "tương tự Task N", hay bước nào mô tả việc cần
làm mà không đưa code. Mọi bước viết code đều có khối code đầy đủ.

**3. Nhất quán kiểu và tên.** Đối chiếu tên dùng ở task sau với tên định nghĩa ở task trước:
`EnergyGate.ShouldSend`, `WirePacer.MayProduce`/`.Produced`/`.Backlog`,
`SessionClock.SessionOpened`/`.GoAwayReceived`/`.ShouldRotate`,
`LiveMessages.Setup`/`.AudioChunk`/`.Parse`/`.WireRate`/`.BackRate`/`.ChunkBytes`,
`ServerEvent.GoAwayTimeLeft`/`.ResumptionHandle`/`.Audio`/`.InputTranscript`/`.InputLanguage`/`.OutputTranscript`,
`IAudioChunkSource.Read`/`.Start`/`.Stop`/`.DeviceName`, `IAudioSink.Write`,
`LiveSession.BuildUrl`/`.OpenAsync`/`.SendAudioAsync`/`.ReceiveAsync`/`.CloseAsync`/`.State`/`.CloseReason`,
`ReconnectPolicy.IsFatal`/`.ShouldRetry`/`.Reset`/`.ConsecutiveFailures`,
`TranscriptLog.FileNameFor`/`.Create`/`.Line`/`.Path`,
`AppSettings` tám trường và `.Default`, `SettingsValidator.Validate`/`.ValidateBeforeStart`,
`SettingsLoader.FromJson`/`.Load`, `DeviceLookup.FindRender`/`.ActiveRenderNames`,
`DeviceProbe.Measure`, `ProbeResult` bốn trường — tất cả khớp giữa nơi định nghĩa và nơi dùng.

**Số test cộng dồn:** 168 → 179 (T2) → 192 (T3) → 213 (T4) → 235 (T5) → 240 (T7) → 250 (T8).
Task 1, 6, 9, 10 không thêm test, và mỗi task đều nói rõ vì sao.

