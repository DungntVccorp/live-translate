# LiveTranslate chiều nói — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Thêm chiều nói vào LiveTranslate: mic thật → Gemini Live dịch sang tiếng Nhật → `CABLE-A Input` → app họp nghe ở `CABLE-A Output`, bật bằng push-to-talk, chạy song song chiều nghe hiện có trong cùng một tiến trình.

**Architecture:** Một tiến trình, hai `TranslateEngine`. Vòng đời một lần chạy (thiết bị, log, engine, huỷ) tách từ `TrayApp` ra `TranslationRun`; `TrayApp` giữ hai instance `_listen` và `_speak`. Engine nhận thêm `Func<bool>? talkHeld` + `tailMs`; khi khác null, `PushToTalkGate` (thuần logic, test kín) quyết định Drop / Send / Flush / EndTurn trước `EnergyGate`; Flush gửi 1s số 0 sau khi nhả phím (spike: `audioStreamEnd` không có tác dụng). Cấu hình chiều nói là mục `speak` tuỳ chọn, áp lên bản chung bằng `SpeakSettings.ApplyTo`.

**Tech Stack:** .NET 8 WinForms (`net8.0-windows10.0.19041.0`), NAudio 2.2.1 (WASAPI + MediaFoundation), `System.Text.Json`, xUnit 2.9.2 với fake viết tay, `user32!GetAsyncKeyState` qua P/Invoke.

**Spec:** `docs/superpowers/specs/2026-10-12-live-translate-speak-design.md` (đọc cùng với plan này; spec v1 là `docs/superpowers/specs/2026-09-11-live-translate-design.md`).

## Global Constraints

- Chạy mọi lệnh từ gốc worktree `D:\example\.claude\worktrees\index-repo-e3425e`, nhánh `feat/live-translate-speak`.
- `dotnet` có trên PATH; nếu không thấy: `export PATH="/c/Program Files/dotnet:$PATH"`.
- Lệnh test: `dotnet test --nologo -v q`. Mốc trước plan: **LiveTranslate.Tests 89 xanh, VirtualMicTts.Tests 168 xanh.** Mỗi task ghi số mới; VirtualMicTts.Tests luôn là 168.
- **Test cũ không được sửa, chỉ được thêm** (test mới nằm trong file mới). Sau MỖI task, lệnh này phải không in gì: `git diff 03ca547 -- tests | grep '^-[^-]'`
- Mọi chữ ký bị đổi phải có tham số mặc định giữ đúng hành vi cũ — chiều nghe không được đổi hành vi.
- Commit message ASCII không dấu, kết thúc bằng dòng `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- **Không bao giờ `git add -A` trần.** Dùng đường dẫn cụ thể như trong từng task (hoặc `git add -A -- src tests docs README.md`).
- **apiKey không bao giờ ra log, màn hình hay thông điệp lỗi.** Không log URL vì URL chứa `?key=`.
- Không thêm NuGet.
- `src/LiveTranslate/settings.json` **không được thêm `speak`** — file của người dùng hiện tại phải chạy y như cũ.
- Comment, thông điệp UI và tên test viết tiếng Việt (tên test không dấu, kiểu `Doi_duoc_...`); test dùng `namespace LiveTranslate.Tests;` và `using Xunit;`.

---

### Task 0: Spike chạy thật — PHẢI ĐẠT trước khi viết code

Chạy ở **phiên chính**, không giao subagent: cần key của người dùng. Code spike là đồ bỏ, nằm trong scratchpad, không vào repo. Chỉ file kết quả vào repo.

**Files:**
- Create (scratchpad, bỏ đi): `<scratchpad>/speak-spike/speak-spike.csproj`, `<scratchpad>/speak-spike/Program.cs`, `<scratchpad>/speak-spike/speech16k.wav`
- Create (repo): `docs/superpowers/specs/2026-10-12-live-translate-speak-spike-run.txt`

`<scratchpad>` = `C:\Users\user\AppData\Local\Temp\claude\D--example--claude-worktrees-index-repo-e3425e\10697c8f-1d71-461c-a57e-ab9092167c82\scratchpad`

**Interfaces:**
- Consumes: không có.
- Produces: kết luận cho hai câu hỏi của spec §7 Task 0. Task 2 và Task 7 phụ thuộc vào kết luận 1; toàn bộ plan phụ thuộc vào kết luận 2.

- [ ] **Step 1: Tạo project spike**

`<scratchpad>/speak-spike/speak-spike.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
</Project>
```

`<scratchpad>/speak-spike/Program.cs`:

```csharp
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

// Spike bỏ đi. Câu hỏi: (1) audioStreamEnd có làm model live-translate dịch nốt câu cuối không,
// so với "dừng gửi" và "gửi 1s im lặng"; (2) hai phiên song song trên một key có sống không.
const string Model = "models/gemini-3.5-live-translate-preview";
const string Url = "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent?key=";

var key = Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? "";
if (key.Length == 0) { Console.WriteLine("Thiếu biến môi trường GEMINI_API_KEY"); return 2; }

var mode = args.Length > 0 ? args[0] : "end";
var gap = args.Length > 1 ? int.Parse(args[1]) : 10;
var speech = ReadWavData(args.Length > 2 ? args[2] : "speech16k.wav");
var sw = Stopwatch.StartNew();
var logLock = new object();

// Tự ghi run.txt bằng UTF-8: Tee-Object của PowerShell 5.1 ghi UTF-16 (grep tìm key sẽ trượt)
// và console OEM biến dòng tiếng Nhật thành "????".
lock (logLock) File.AppendAllText("run.txt", $"=== {string.Join(' ', args)} ===\n", Encoding.UTF8);

if (mode == "parallel") await Task.WhenAll(Run("A", "twoturns", 90), Run("B", "twoturns", 90));
else await Run("-", mode, gap);
return 0;

// KHÔNG BAO GIỜ in URL. Mọi dòng đi qua Replace để thông điệp ngoại lệ có lỡ chứa key cũng không lộ.
void Log(string tag, string text)
{
    var line = $"[{sw.Elapsed.TotalSeconds,7:F1}s] {tag} {text}".Replace(key, "***");
    Console.WriteLine(line);
    lock (logLock) File.AppendAllText("run.txt", line + "\n", Encoding.UTF8);  // mode parallel ghi từ hai task
}

async Task Run(string tag, string m, int gapSeconds)
{
    using var ws = new ClientWebSocket();
    try
    {
        await ws.ConnectAsync(new Uri(Url + key), CancellationToken.None);
        await SendJson(ws, new JsonObject
        {
            ["setup"] = new JsonObject
            {
                ["model"] = Model,
                ["generationConfig"] = new JsonObject
                {
                    ["responseModalities"] = new JsonArray("AUDIO"),
                    ["translationConfig"] = new JsonObject
                    {
                        ["targetLanguageCode"] = "ja",
                        ["echoTargetLanguage"] = true,
                    },
                },
                ["inputAudioTranscription"] = new JsonObject(),
                ["outputAudioTranscription"] = new JsonObject(),
            },
        });

        var recv = Receive(ws, tag);
        await Task.Delay(1000);

        Log(tag, "bắt đầu nói");
        await Stream(ws, speech);
        Log(tag, "dừng nói");

        switch (m)
        {
            case "end":
                await EndStream(ws, tag);
                break;
            case "none":
                Log(tag, "dừng gửi, không báo gì");
                break;
            case "silence":
                Log(tag, "gửi 1s im lặng");
                await Stream(ws, new byte[32000]);
                break;
            case "twoturns":
                await EndStream(ws, tag);
                Log(tag, $"chờ {gapSeconds}s không gửi gì");
                await Task.Delay(gapSeconds * 1000);
                Log(tag, "lượt hai: bắt đầu nói");
                await Stream(ws, speech);
                await EndStream(ws, tag);
                break;
        }

        await Task.Delay(15000);
        await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
        await Task.WhenAny(recv, Task.Delay(3000));
    }
    catch (Exception ex)
    {
        Log(tag, "LỖI " + ex.Message);
    }
}

async Task Stream(ClientWebSocket ws, byte[] pcm)
{
    // Đúng nhịp và đúng hình dạng LiveMessages.AudioChunk: 3200 byte (100 ms ở 16 kHz) mỗi 100 ms.
    for (var off = 0; off < pcm.Length; off += 3200)
    {
        var n = Math.Min(3200, pcm.Length - off);
        await SendJson(ws, new JsonObject
        {
            ["realtimeInput"] = new JsonObject
            {
                ["audio"] = new JsonObject
                {
                    ["data"] = Convert.ToBase64String(pcm, off, n),
                    ["mimeType"] = "audio/pcm;rate=16000",
                },
            },
        });
        await Task.Delay(100);
    }
}

async Task EndStream(ClientWebSocket ws, string tag)
{
    Log(tag, "gửi audioStreamEnd");
    await SendJson(ws, new JsonObject { ["realtimeInput"] = new JsonObject { ["audioStreamEnd"] = true } });
}

static Task SendJson(ClientWebSocket ws, JsonNode node) =>
    ws.SendAsync(Encoding.UTF8.GetBytes(node.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);

async Task Receive(ClientWebSocket ws, string tag)
{
    var buf = new byte[1 << 16];
    try
    {
        while (ws.State is WebSocketState.Open or WebSocketState.CloseSent)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buf, CancellationToken.None);
                ms.Write(buf, 0, r.Count);
            } while (!r.EndOfMessage);

            if (r.MessageType == WebSocketMessageType.Close)
            {
                Log(tag, $"CLOSE {(int?)ws.CloseStatus} {ws.CloseStatus} — {ws.CloseStatusDescription}");
                return;
            }

            var msg = JsonNode.Parse(ms.ToArray());
            if (msg?["setupComplete"] is not null) Log(tag, "setupComplete");

            var sc = msg?["serverContent"];
            if (sc is null) continue;

            if (sc["inputTranscription"]?["text"]?.GetValue<string>() is { } src) Log(tag, "GỐC  " + src);
            if (sc["outputTranscription"]?["text"]?.GetValue<string>() is { } dst) Log(tag, "DỊCH " + dst);

            if (sc["modelTurn"]?["parts"] is JsonArray parts)
                foreach (var p in parts)
                    if (p?["inlineData"]?["data"]?.GetValue<string>() is { } b64)
                        Log(tag, $"audio {b64.Length * 3 / 4} B");

            if (sc["turnComplete"]?.GetValue<bool>() == true) Log(tag, "turnComplete");
        }
    }
    catch (Exception ex)
    {
        Log(tag, "nhận hỏng: " + ex.Message);
    }
}

static byte[] ReadWavData(string path)
{
    // Duyệt chunk RIFF thay vì giả định header 44 byte: System.Speech có thể chèn chunk khác.
    var b = File.ReadAllBytes(path);
    for (var i = 12; i + 8 <= b.Length;)
    {
        var id = Encoding.ASCII.GetString(b, i, 4);
        var size = BitConverter.ToInt32(b, i + 4);
        if (id == "data") return b[(i + 8)..(i + 8 + size)];
        i += 8 + size + (size & 1);
    }
    throw new InvalidDataException("WAV không có chunk data");
}
```

- [ ] **Step 2: Tạo file tiếng nói 16 kHz mono 16-bit**

Chạy bằng PowerShell 5.1, trong `<scratchpad>/speak-spike`:

```powershell
Add-Type -AssemblyName System.Speech
$s = New-Object System.Speech.Synthesis.SpeechSynthesizer
$fmt = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)
$s.SetOutputToWaveFile("$PWD\speech16k.wav", $fmt)
$s.Speak("Good morning everyone. Today we will review the release schedule and decide who owns the database migration.")
$s.Dispose()
```

Expected: `speech16k.wav` khoảng 200–250 KB (6–8 giây).

- [ ] **Step 3: Build spike**

Run: `dotnet build <scratchpad>/speak-spike -v q`
Expected: `Build succeeded`, 0 error.

- [ ] **Step 4: Người dùng cấp key và chạy sáu lần**

Key KHÔNG đi qua chat, KHÔNG nằm trong lệnh Bash của agent. Nhờ người dùng mở terminal của họ trong `<scratchpad>/speak-spike`, đặt `$env:GEMINI_API_KEY = "..."` rồi chạy lần lượt (spike tự ghi `run.txt` bằng UTF-8 — không dùng Tee, không redirect):

```powershell
foreach ($a in @("end", "none", "silence", "twoturns 10", "twoturns 180", "parallel")) { dotnet run --no-build -- $a.Split(' ') }
```

Tổng thời gian ≈ 8 phút. Agent đọc kết quả bằng `read_terminal` hoặc đọc `run.txt`.

- [ ] **Step 5: Kiểm key không lộ rồi ghi kết quả vào repo**

Đọc `run.txt`, xác nhận không có chuỗi `key=` hay `AIza` nào (`grep -c "AIza\|key=" run.txt` phải ra `0`). Chép nội dung sang `docs/superpowers/specs/2026-10-12-live-translate-speak-spike-run.txt`, thêm phần đầu tóm tắt:

```
Spike chiều nói — 2026-10-12, model models/gemini-3.5-live-translate-preview, target ja.
1. audioStreamEnd: <câu cuối có ra không, sau bao nhiêu giây kể từ "gửi audioStreamEnd"; so với none và silence>
2. Hai phiên song song: <cả A và B đều setupComplete và dịch được cả hai lượt? có CLOSE nào không?>
3. Lượt hai sau 10s / 180s im: <phiên có dịch tiếp không>
Kết luận: <đi tiếp / sửa spec / dừng>
```

- [ ] **Step 6: Áp luật dừng**

- Mode `end` dịch ra trọn câu cuối và không có CLOSE 1007 → **đi tiếp** Task 1.
- Có CLOSE 1007, hoặc `end` không ra câu cuối mà `silence` có → **dừng**: sửa spec §4.2 thành "EndTurn = gửi N ms số 0" (N lấy từ lần đo), sửa Task 2/Task 7 của plan này cho khớp, commit cả hai, rồi mới đi tiếp.
- `twoturns` không dịch lượt hai, hoặc `parallel` có phiên bị từ chối/đóng → **dừng, báo người dùng**; thiết kế B không chạy được trên key này.

- [ ] **Step 7: Commit**

```bash
git add docs/superpowers/specs/2026-10-12-live-translate-speak-spike-run.txt
git commit -m "docs: ket qua spike audioStreamEnd va hai phien song song

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 1: `PushToTalkGate`

**Files:**
- Create: `src/LiveTranslate/Core/PushToTalkGate.cs`
- Test: `tests/LiveTranslate.Tests/PushToTalkGateTests.cs`

**Interfaces:**
- Consumes: không có.
- Produces: `namespace LiveTranslate.Core; public enum TalkDecision { Drop, Send, EndTurn }`, `public sealed class PushToTalkGate { public PushToTalkGate(TimeSpan tail); public TalkDecision Next(bool held, TimeSpan now); }` — Task 7 dùng.

- [ ] **Step 1: Viết test hỏng**

`tests/LiveTranslate.Tests/PushToTalkGateTests.cs`:

```csharp
using LiveTranslate.Core;
using Xunit;

namespace LiveTranslate.Tests;

public class PushToTalkGateTests
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static PushToTalkGate Gate(int tailMs = 300) => new(Ms(tailMs));

    [Fact]
    public void Chua_tung_giu_phim_thi_bo_het()
    {
        var gate = Gate();
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(0)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(5000)));
    }

    [Fact]
    public void Dang_giu_phim_thi_gui()
    {
        var gate = Gate();
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(100)));
    }

    [Fact]
    public void Nha_phim_thi_gui_not_duoi_roi_bao_het_luot_dung_mot_lan()
    {
        var gate = Gate();
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(100)));     // mốc nhả
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(399)));     // còn trong đuôi
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(400)));  // đủ 300 ms
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(500)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(600)));
    }

    [Fact]
    public void Giu_lai_giua_duoi_thi_tiep_tuc_luot_cu_khong_bao_het_luot()
    {
        var gate = Gate();
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(100)));
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(200)));      // giữ lại: đuôi xoá
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(300)));     // mốc nhả MỚI
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(500)));     // 200 ms < 300
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(600)));
    }

    [Fact]
    public void Duoi_bang_khong_thi_bao_het_luot_ngay_khi_nha()
    {
        var gate = Gate(tailMs: 0);
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(100)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(200)));
    }

    [Fact]
    public void Luot_thu_hai_cung_bao_het_luot()
    {
        var gate = Gate();
        gate.Next(true, Ms(0));
        gate.Next(false, Ms(100));
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(400)));

        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(1000)));
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(1100)));
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(1400)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(1500)));
    }
}
```

- [ ] **Step 2: Chạy test, xác nhận hỏng**

Run: `dotnet test --nologo -v q --filter "FullyQualifiedName~PushToTalkGateTests"`
Expected: lỗi biên dịch — `The type or namespace name 'PushToTalkGate' could not be found`.

- [ ] **Step 3: Hiện thực**

`src/LiveTranslate/Core/PushToTalkGate.cs`:

```csharp
namespace LiveTranslate.Core;

public enum TalkDecision
{
    /// <summary>Bỏ chunk này: không ai đang nói.</summary>
    Drop,

    /// <summary>Gửi chunk này (vẫn còn qua <see cref="EnergyGate"/> phía sau).</summary>
    Send,

    /// <summary>Bỏ chunk này và báo server hết lượt nói. Đúng một lần sau mỗi lượt.</summary>
    EndTurn,
}

/// <summary>
/// Quyết định chunk nào của chiều nói được gửi, theo trạng thái phím push-to-talk.
/// </summary>
/// <remarks>
/// Có <b>đuôi</b> vì mic trễ vài chục mili-giây và người ta hay nhả phím trước khi dứt âm cuối.
/// Có <see cref="TalkDecision.EndTurn"/> vì dừng gửi đột ngột thì server không thấy câu đã hết
/// và có thể giữ câu cuối lại chờ thêm tiếng — xem spec chiều nói §4.2 và kết quả spike.
/// Không giữ đồng hồ riêng: thời điểm do người gọi đưa vào, nên test không cần chờ thật.
/// </remarks>
public sealed class PushToTalkGate
{
    private readonly TimeSpan _tail;
    private bool _inTurn;
    private TimeSpan? _releasedAt;

    public PushToTalkGate(TimeSpan tail) => _tail = tail;

    public TalkDecision Next(bool held, TimeSpan now)
    {
        if (held)
        {
            // Giữ lại giữa đuôi là CÙNG một lượt: xoá mốc nhả, không báo hết lượt.
            _inTurn = true;
            _releasedAt = null;
            return TalkDecision.Send;
        }

        if (!_inTurn) return TalkDecision.Drop;

        _releasedAt ??= now;
        if (now - _releasedAt.Value < _tail) return TalkDecision.Send;

        _inTurn = false;
        _releasedAt = null;
        return TalkDecision.EndTurn;
    }
}
```

- [ ] **Step 4: Chạy test, xác nhận xanh**

Run: `dotnet test --nologo -v q`
Expected: LiveTranslate.Tests **95** xanh, VirtualMicTts.Tests 168 xanh. Rồi `git diff 03ca547 -- tests | grep '^-[^-]'` không in gì.

- [ ] **Step 5: Commit**

```bash
git add src/LiveTranslate/Core/PushToTalkGate.cs tests/LiveTranslate.Tests/PushToTalkGateTests.cs
git commit -m "feat: PushToTalkGate quyet dinh gui theo phim giu, co duoi va bao het luot

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 2: ~~Tin nhắn `audioStreamEnd`~~ — BỎ

Spike (Task 0) cho thấy `audioStreamEnd` được server nhận nhưng không có tác dụng trên model `live-translate`: câu cuối vẫn cụt, y như không gửi gì. Thay bằng pha `Flush` (gửi 1s số 0) ở Task 7. Không có code, không có commit.

---

### Task 3: `TranscriptLog` có hậu tố

**Files:**
- Modify: `src/LiveTranslate/TranscriptLog.cs` (hai hàm `FileNameFor` và `Create`)
- Test: `tests/LiveTranslate.Tests/TranscriptLogSuffixTests.cs`

**Interfaces:**
- Consumes: không có.
- Produces: `public static string TranscriptLog.FileNameFor(DateTime at, string? suffix = null)`, `public static TranscriptLog TranscriptLog.Create(string directory, DateTime now, string? suffix = null)` — Task 8 truyền `"nghe"` / `"noi"`.

- [ ] **Step 1: Viết test hỏng**

`tests/LiveTranslate.Tests/TranscriptLogSuffixTests.cs`:

```csharp
using LiveTranslate;
using Xunit;

namespace LiveTranslate.Tests;

public class TranscriptLogSuffixTests
{
    [Fact]
    public void Ten_file_co_hau_to_chieu()
    {
        var at = new DateTime(2026, 10, 12, 9, 30, 0, DateTimeKind.Local);
        Assert.Equal("2026-10-12_093000_nghe.log", TranscriptLog.FileNameFor(at, "nghe"));
    }

    [Fact]
    public void Hai_chieu_bat_cung_giay_ra_hai_file_khac_nhau()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = new DateTime(2026, 10, 12, 9, 30, 0);
            using var nghe = TranscriptLog.Create(dir, now, "nghe");
            using var noi = TranscriptLog.Create(dir, now, "noi");

            Assert.NotEqual(nghe.Path, noi.Path);
            Assert.EndsWith("_noi.log", noi.Path);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
```

Lưu ý: `using var` dispose ở cuối khối `try`, TRƯỚC `finally` — nên `Directory.Delete` không đụng file đang mở.

- [ ] **Step 2: Chạy test, xác nhận hỏng**

Run: `dotnet test --nologo -v q --filter "FullyQualifiedName~TranscriptLogSuffixTests"`
Expected: lỗi biên dịch — `No overload for method 'FileNameFor' takes 2 arguments`.

- [ ] **Step 3: Hiện thực**

Trong `src/LiveTranslate/TranscriptLog.cs`, thay:

```csharp
    public static string FileNameFor(DateTime at) =>
        at.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture) + ".log";

    public static TranscriptLog Create(string directory, DateTime now)
    {
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, FileNameFor(now));
```

bằng:

```csharp
    /// <param name="suffix">Tên chiều ("nghe"/"noi"). Hai chiều bật cùng giây không được đè file nhau.</param>
    public static string FileNameFor(DateTime at, string? suffix = null) =>
        at.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture)
        + (string.IsNullOrEmpty(suffix) ? "" : "_" + suffix)
        + ".log";

    public static TranscriptLog Create(string directory, DateTime now, string? suffix = null)
    {
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, FileNameFor(now, suffix));
```

- [ ] **Step 4: Chạy test, xác nhận xanh**

Run: `dotnet test --nologo -v q`
Expected: LiveTranslate.Tests **98** xanh (hai test tên file cũ vẫn xanh: không hậu tố thì tên y như cũ), VirtualMicTts.Tests 168. `git diff 03ca547 -- tests | grep '^-[^-]'` không in gì.

- [ ] **Step 5: Commit**

```bash
git add src/LiveTranslate/TranscriptLog.cs tests/LiveTranslate.Tests/TranscriptLogSuffixTests.cs
git commit -m "feat: ten file transcript co hau to chieu dich

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 4: Cấu hình `speak`

**Files:**
- Create: `src/LiveTranslate/Config/SpeakSettings.cs`
- Modify: `src/LiveTranslate/Config/AppSettings.cs` (thêm tham số cuối)
- Modify: `src/LiveTranslate/Config/SettingsLoader.cs` (dựng `Speak`, thêm `SpeakSection`, `PushToTalkSection`, `ParseKey`)
- Modify: `src/LiveTranslate/Config/SettingsValidator.cs` (thêm `ValidateSpeak`, `KeyNotSwallowed`)
- Test: `tests/LiveTranslate.Tests/SpeakSettingsTests.cs`

**Interfaces:**
- Consumes: không có.
- Produces:
  - `public sealed record SpeakSettings(string TargetLanguageCode, bool EchoTargetLanguage, string CaptureDeviceMatch, string OutputDeviceMatch, Keys PushToTalkKey, int PushToTalkTailMs, float GateThreshold, int GateHangoverMs)` với `public static SpeakSettings Default` và `public AppSettings ApplyTo(AppSettings shared)`.
  - `AppSettings` có thêm thuộc tính cuối `SpeakSettings? Speak` (mặc định `null`).
  - Task 8 dùng `_settings.Speak`, `sp.ApplyTo(_settings)`, `sp.PushToTalkKey`, `sp.PushToTalkTailMs`, `sp.CaptureDeviceMatch`, `sp.OutputDeviceMatch`.

- [ ] **Step 1: Viết test hỏng**

`tests/LiveTranslate.Tests/SpeakSettingsTests.cs`:

```csharp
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
        Assert.Equal("CABLE-A Input", s.Speak.OutputDeviceMatch);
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
```

- [ ] **Step 2: Chạy test, xác nhận hỏng**

Run: `dotnet test --nologo -v q --filter "FullyQualifiedName~SpeakSettingsTests"`
Expected: lỗi biên dịch — `The type or namespace name 'SpeakSettings' could not be found`.

- [ ] **Step 3: Tạo `SpeakSettings`**

`src/LiveTranslate/Config/SpeakSettings.cs`:

```csharp
namespace LiveTranslate.Config;

/// <summary>
/// Cấu hình riêng của chiều nói (mục <c>speak</c> trong settings.json). <c>apiKey</c>, <c>model</c>
/// và <c>session.rotateAfterSeconds</c> KHÔNG nằm đây: hai chiều dùng chung.
/// </summary>
public sealed record SpeakSettings(
    string TargetLanguageCode,
    bool EchoTargetLanguage,
    string CaptureDeviceMatch,
    string OutputDeviceMatch,
    Keys PushToTalkKey,
    int PushToTalkTailMs,
    float GateThreshold,
    int GateHangoverMs)
{
    /// <summary>
    /// Mặc định khi một trường con của <c>speak</c> vắng. <see cref="CaptureDeviceMatch"/> cố ý
    /// rỗng — tên mic khác nhau trên mỗi máy, đoán sai là dịch nhầm thiết bị — và bộ kiểm từ chối
    /// nó. Gate bằng 0: phím là tín hiệu chính, giữ phím là gửi mọi chunk không phải im lặng tuyệt
    /// đối (mic thật luôn có nhiễu nền nên thực tế là gửi hết).
    /// </summary>
    public static SpeakSettings Default { get; } = new(
        TargetLanguageCode: "ja",
        EchoTargetLanguage: true,
        CaptureDeviceMatch: "",
        OutputDeviceMatch: "CABLE-A Input",
        PushToTalkKey: Keys.F8,
        PushToTalkTailMs: 300,
        GateThreshold: 0f,
        GateHangoverMs: 0);

    /// <summary>
    /// Bản <see cref="AppSettings"/> cho engine của chiều nói: trường chiều nói đè lên, trường
    /// dùng chung giữ nguyên. <c>Speak</c> của kết quả là null — engine không cần biết có hai chiều.
    /// </summary>
    public AppSettings ApplyTo(AppSettings shared) => shared with
    {
        TargetLanguageCode = TargetLanguageCode,
        EchoTargetLanguage = EchoTargetLanguage,
        CaptureDeviceMatch = CaptureDeviceMatch,
        OutputDeviceMatch = OutputDeviceMatch,
        GateThreshold = GateThreshold,
        GateHangoverMs = GateHangoverMs,
        Speak = null,
    };
}
```

- [ ] **Step 4: Thêm `Speak` vào `AppSettings`**

Trong `src/LiveTranslate/Config/AppSettings.cs`, thay:

```csharp
    int GateHangoverMs,
    int RotateAfterSeconds)
{
```

bằng:

```csharp
    int GateHangoverMs,
    int RotateAfterSeconds,
    SpeakSettings? Speak = null)   // null = không có mục speak: nút "Bật dịch nói" bị mờ
{
```

(`Default` giữ nguyên — không ghi `Speak` nghĩa là null.)

- [ ] **Step 5: Nạp `speak` trong `SettingsLoader`**

Trong `src/LiveTranslate/Config/SettingsLoader.cs`:

(a) Thay dòng

```csharp
            RotateAfterSeconds: file?.Session?.RotateAfterSeconds ?? d.RotateAfterSeconds);
```

bằng

```csharp
            RotateAfterSeconds: file?.Session?.RotateAfterSeconds ?? d.RotateAfterSeconds,
            Speak: file?.Speak is { } speak ? ToSpeak(speak) : null);
```

(b) Ngay TRƯỚC khối `/// <summary> Phản chiếu đúng hình dạng JSON lồng...` của `SettingsFile`, thêm:

```csharp
    private static SpeakSettings ToSpeak(SettingsFile.SpeakSection s)
    {
        var d = SpeakSettings.Default;
        return new SpeakSettings(
            TargetLanguageCode: s.TargetLanguageCode ?? d.TargetLanguageCode,
            EchoTargetLanguage: s.EchoTargetLanguage ?? d.EchoTargetLanguage,
            CaptureDeviceMatch: s.Capture?.DeviceMatch ?? d.CaptureDeviceMatch,
            OutputDeviceMatch: s.Output?.DeviceMatch ?? d.OutputDeviceMatch,
            PushToTalkKey: s.PushToTalk?.Key is { } name ? ParseKey(name) : d.PushToTalkKey,
            PushToTalkTailMs: s.PushToTalk?.TailMs ?? d.PushToTalkTailMs,
            GateThreshold: s.Gate?.Threshold ?? d.GateThreshold,
            GateHangoverMs: s.Gate?.HangoverMs ?? d.GateHangoverMs);
    }

    /// <remarks>
    /// Giá trị của <see cref="Keys"/> chính là mã VK của Win32, nên đưa thẳng được vào
    /// GetAsyncKeyState. TryParse nhận cả "F8, Shift" (cờ) và "None" — loại chúng là việc của
    /// <see cref="SettingsValidator"/>, ở đây chỉ loại tên không tồn tại.
    /// </remarks>
    private static Keys ParseKey(string name) =>
        Enum.TryParse<Keys>(name, ignoreCase: true, out var key)
            ? key
            : throw new InvalidOperationException(
                $"speak.pushToTalk.key = \"{name}\" không phải tên phím. Dùng tên trong "
                + "System.Windows.Forms.Keys, ví dụ \"F8\". " + SettingsValidator.KeyNotSwallowed);
```

(c) Trong `SettingsFile`, sau `public SessionSection? Session { get; set; }`, thêm:

```csharp
        public SpeakSection? Speak { get; set; }
```

và sau lớp lồng `SessionSection`, thêm:

```csharp

        internal sealed class SpeakSection
        {
            public string? TargetLanguageCode { get; set; }
            public bool? EchoTargetLanguage { get; set; }
            public DeviceSection? Capture { get; set; }
            public DeviceSection? Output { get; set; }
            public PushToTalkSection? PushToTalk { get; set; }
            public GateSection? Gate { get; set; }
        }

        internal sealed class PushToTalkSection
        {
            public string? Key { get; set; }
            public int? TailMs { get; set; }
        }
```

- [ ] **Step 6: Luật kiểm trong `SettingsValidator`**

Trong `src/LiveTranslate/Config/SettingsValidator.cs`:

(a) Ngay sau hằng `MaxRotateAfterSeconds`, thêm:

```csharp

    /// <summary>Ghi trong mọi thông điệp về phím: đây là cái bẫy người dùng không tự đoán ra.</summary>
    internal const string KeyNotSwallowed =
        "Phím KHÔNG bị nuốt: nó vẫn tới app đang focus, nên chọn phím app họp không dùng.";
```

(b) Trong `Validate`, ngay TRƯỚC `return null;` cuối hàm, thêm:

```csharp
        if (s.Speak is not null) return ValidateSpeak(s.Speak, s.CaptureDeviceMatch);

```

(c) Ngay trước `MayResolveToSameDevice`, thêm:

```csharp
    private static string? ValidateSpeak(SpeakSettings sp, string listenCapture)
    {
        if (string.IsNullOrWhiteSpace(sp.TargetLanguageCode))
            return "speak.targetLanguageCode không được để trống.";

        if (string.IsNullOrWhiteSpace(sp.CaptureDeviceMatch))
            return "speak.capture.deviceMatch bắt buộc khi có mục speak — tên mic khác nhau trên mỗi "
                 + "máy, đoán sai là dịch nhầm thiết bị. Chọn mic trong menu \"Mic\" hoặc ghi vào settings.json.";

        if (string.IsNullOrWhiteSpace(sp.OutputDeviceMatch))
            return "speak.output.deviceMatch không được để trống.";

        if (sp.GateThreshold is < 0f or > 1f)
            return "speak.gate.threshold phải nằm trong khoảng 0..1.";

        if (sp.GateHangoverMs < 0)
            return "speak.gate.hangoverMs không được âm.";

        if (sp.PushToTalkTailMs < 0)
            return "speak.pushToTalk.tailMs không được âm.";

        // Một phím đơn là một mã VK trong 1..254 có tên. Ngoài khoảng đó là None hoặc có cờ
        // modifier (Control, "F8, Shift", KeyCode); trong khoảng mà không có tên là số rác.
        if (sp.PushToTalkKey is <= Keys.None or > Keys.OemClear || !Enum.IsDefined(sp.PushToTalkKey))
            return "speak.pushToTalk.key chỉ nhận MỘT phím đơn có tên trong System.Windows.Forms.Keys, "
                 + "ví dụ \"F8\" — không nhận tổ hợp Ctrl/Shift/Alt, không nhận \"None\". " + KeyNotSwallowed;

        // Chống vòng lặp chéo: tiếng Nhật bơm vào speak.output mà chiều nghe lại bắt chính thiết
        // bị đó thì nó bị dịch ngược về tai người dùng.
        if (MayResolveToSameDevice(sp.OutputDeviceMatch, listenCapture))
            return "speak.output.deviceMatch và capture.deviceMatch (chiều nghe) có thể trỏ cùng một "
                 + "thiết bị. Tiếng Nhật bơm vào app họp sẽ bị chiều nghe bắt lại rồi dịch về tai bạn.";

        return null;
    }

```

Không cần luật `speak.capture` ≠ `speak.output`: một bên tìm trong danh sách THU, một bên trong danh sách PHÁT (spec §3.1).

- [ ] **Step 7: Chạy test, xác nhận xanh**

Run: `dotnet test --nologo -v q`
Expected: LiveTranslate.Tests **113** xanh (89 cũ + 6 + 1 + 2 + 15), VirtualMicTts.Tests 168. `git diff 03ca547 -- tests | grep '^-[^-]'` không in gì. Các test `SettingsLoaderTests`/`SettingsValidatorTests` cũ xanh nguyên — chứng cứ file không có `speak` vẫn nạp như cũ.

- [ ] **Step 8: Commit**

```bash
git add src/LiveTranslate/Config/SpeakSettings.cs src/LiveTranslate/Config/AppSettings.cs src/LiveTranslate/Config/SettingsLoader.cs src/LiveTranslate/Config/SettingsValidator.cs tests/LiveTranslate.Tests/SpeakSettingsTests.cs
git commit -m "feat: muc speak tuy chon trong settings.json, co luat chong vong lap cheo

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 5: `SettingsWriter` nhận đường dẫn chấm

**Files:**
- Modify: `src/LiveTranslate/Config/SettingsWriter.cs` (thân `PatchDeviceMatch` sau đoạn kiểm root, thêm hai helper)
- Test: `tests/LiveTranslate.Tests/SettingsWriterNestedTests.cs`

**Interfaces:**
- Consumes: không có.
- Produces: `SettingsWriter.PatchDeviceMatch(json, "speak.capture" | "speak.output" | "capture" | "output", deviceName)` — Task 8 dùng.

- [ ] **Step 1: Viết test hỏng**

`tests/LiveTranslate.Tests/SettingsWriterNestedTests.cs`:

```csharp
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
```

- [ ] **Step 2: Chạy test, xác nhận hỏng**

Run: `dotnet test --nologo -v q --filter "FullyQualifiedName~SettingsWriterNestedTests"`
Expected: FAIL — với code hiện tại `"speak.capture"` bị coi là MỘT khoá tên `speak.capture`, nên `root["speak"]` là null (NullReferenceException) ở cả ba test.

- [ ] **Step 3: Hiện thực**

Trong `src/LiveTranslate/Config/SettingsWriter.cs`:

(a) Đổi `<param name="section">"capture" hoặc "output".</param>` thành:

```csharp
    /// <param name="section">"capture", "output", "speak.capture" hoặc "speak.output" — đường dẫn chấm.</param>
```

(b) Thay toàn bộ đoạn từ comment `// Tìm khoá đang có theo kiểu KHÔNG phân biệt hoa thường...` tới `target[deviceMatchKey] = deviceName;` bằng:

```csharp
        var target = root;
        foreach (var part in section.Split('.')) target = ChildObject(target, part);

        target[FindKey(target, "deviceMatch")] = deviceName;
```

(c) Thêm hai helper sau `PatchDeviceMatch`:

```csharp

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
```

- [ ] **Step 4: Chạy test, xác nhận xanh**

Run: `dotnet test --nologo -v q`
Expected: LiveTranslate.Tests **116** xanh (`SettingsWriterTests` cũ vẫn xanh: đường dẫn một đoạn chạy y như trước), VirtualMicTts.Tests 168. `git diff 03ca547 -- tests | grep '^-[^-]'` không in gì.

- [ ] **Step 5: Commit**

```bash
git add src/LiveTranslate/Config/SettingsWriter.cs tests/LiveTranslate.Tests/SettingsWriterNestedTests.cs
git commit -m "feat: SettingsWriter va duoc muc long theo duong dan cham

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 6: `CaptureSource` (bắt loopback hoặc mic thật) và `DeviceLookup` theo `DataFlow`

Refactor không đổi hành vi chiều nghe. Không có unit test mới (đụng thiết bị thật); kiểm bằng build + toàn bộ test cũ.

**Files:**
- Rename + Modify: `src/LiveTranslate/Audio/LoopbackSource.cs` → `src/LiveTranslate/Audio/CaptureSource.cs`
- Modify: `src/LiveTranslate/Audio/DeviceLookup.cs` (thay toàn bộ)
- Modify: `src/LiveTranslate/Audio/IAudioChunkSource.cs` (remarks)
- Modify: `src/LiveTranslate/Audio/TranslateStreamPlayer.cs:74` (comment)
- Modify: `src/LiveTranslate/Program.cs:34,38`
- Modify: `src/LiveTranslate/TrayApp.cs` (các chỗ gọi)

**Interfaces:**
- Consumes: `VirtualMicTts.Audio.DeviceMatcher.FindIndex(IReadOnlyList<string>, string)` (có sẵn).
- Produces: `public sealed class CaptureSource : IAudioChunkSource { public CaptureSource(MMDevice device, bool loopback); }`; `public static MMDevice? DeviceLookup.Find(MMDeviceEnumerator enumerator, DataFlow flow, string match)`; `public static IReadOnlyList<string> DeviceLookup.ActiveNames(MMDeviceEnumerator enumerator, DataFlow flow)` — Task 8 dùng.

- [ ] **Step 1: Đổi tên file bằng git**

Run: `git mv src/LiveTranslate/Audio/LoopbackSource.cs src/LiveTranslate/Audio/CaptureSource.cs`

- [ ] **Step 2: Sửa `CaptureSource.cs`**

Trong `src/LiveTranslate/Audio/CaptureSource.cs`:

(a) Thay

```csharp
/// <summary>Bắt mọi thứ đang render ra một endpoint, đổi về PCM 16-bit mono 16 kHz.</summary>
public sealed class LoopbackSource : IAudioChunkSource
```

bằng

```csharp
/// <summary>
/// Bắt âm thanh, đổi về PCM 16-bit mono 16 kHz. Hai chế độ: loopback — bắt mọi thứ đang render
/// ra một endpoint PHÁT (chiều nghe); hoặc thu thẳng từ một endpoint THU như mic thật (chiều nói).
/// </summary>
/// <remarks>
/// Một lớp cho cả hai vì mọi thứ sau thiết bị y hệt nhau: <see cref="WasapiLoopbackCapture"/> là
/// lớp con của <see cref="WasapiCapture"/>, và hai bẫy <c>ReadFully</c>/MediaFoundation bên dưới
/// đúng ở mic thật y như ở loopback.
/// </remarks>
public sealed class CaptureSource : IAudioChunkSource
```

(b) Thay `    private readonly WasapiLoopbackCapture _capture;` bằng `    private readonly WasapiCapture _capture;`

(c) Thay

```csharp
    public LoopbackSource(MMDevice device)
    {
```

bằng

```csharp
    /// <param name="loopback">true: <paramref name="device"/> là endpoint PHÁT, bắt loopback.
    /// false: <paramref name="device"/> là endpoint THU (mic).</param>
    public CaptureSource(MMDevice device, bool loopback)
    {
```

(d) Thay `        _capture = new WasapiLoopbackCapture(device);` bằng

```csharp
        _capture = loopback ? new WasapiLoopbackCapture(device) : new WasapiCapture(device);
```

(e) Trong `Stop()`, comment `// TrayApp.Stop() hết hạn chờ 5 giây...` đổi `TrayApp.Stop()` thành `TranslationRun.Stop()` (Task 8 chuyển hàm đó sang). Giữ nguyên phần còn lại của câu.

- [ ] **Step 3: Thay toàn bộ `DeviceLookup.cs`**

`src/LiveTranslate/Audio/DeviceLookup.cs`:

```csharp
using NAudio.CoreAudioApi;
using VirtualMicTts.Audio;

namespace LiveTranslate.Audio;

/// <summary>
/// Tìm endpoint theo chuỗi khớp tên, trong danh sách PHÁT (<see cref="DataFlow.Render"/>) hoặc
/// THU (<see cref="DataFlow.Capture"/>).
/// </summary>
/// <remarks>
/// Dùng lại <see cref="DeviceMatcher"/> của thư viện chung cho phần logic khớp tên, nhưng tự
/// liệt kê thiết bị: <c>IAudioOutputDevice</c> được nặn cho phát một lượt rồi kết thúc, còn ở
/// đây cần <see cref="MMDevice"/> thô để mở <c>WasapiCapture</c>/<c>WasapiLoopbackCapture</c> và
/// để giữ một <c>WasapiOut</c> sống suốt buổi.
/// </remarks>
public static class DeviceLookup
{
    /// <summary>Trả về null nếu không có thiết bị nào khớp. KHÔNG được tự chọn bừa thiết bị khác.</summary>
    public static MMDevice? Find(MMDeviceEnumerator enumerator, DataFlow flow, string match)
    {
        var devices = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active).ToList();
        var index = DeviceMatcher.FindIndex(devices.Select(d => d.FriendlyName).ToList(), match);

        for (var i = 0; i < devices.Count; i++)
        {
            if (i != index) devices[i].Dispose();
        }

        return index < 0 ? null : devices[index];
    }

    /// <summary>Để báo lỗi và dựng menu chọn thiết bị.</summary>
    public static IReadOnlyList<string> ActiveNames(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        var devices = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active).ToList();
        var names = devices.Select(d => d.FriendlyName).ToList();
        foreach (var d in devices) d.Dispose();
        return names;
    }
}
```

- [ ] **Step 4: Sửa remarks và comment còn nhắc tên cũ**

`src/LiveTranslate/Audio/IAudioChunkSource.cs` — thay khối remarks đầu file:

```csharp
/// <remarks>
/// Tồn tại để <c>TranslateEngine</c> không bao giờ nhìn thấy tên thiết bị hay
/// <c>WasapiLoopbackCapture</c>. Chiều dịch ngược sau này chỉ cần một hiện thực khác đọc từ
/// micro thật — xem spec §3.7 và §10.
/// </remarks>
```

bằng:

```csharp
/// <remarks>
/// Tồn tại để <c>TranslateEngine</c> không bao giờ nhìn thấy tên thiết bị hay
/// <c>WasapiCapture</c>. Cả hai chiều dùng chung <c>CaptureSource</c>: chiều nghe bắt loopback,
/// chiều nói thu mic thật.
/// </remarks>
```

và trong remarks của `Read`, thay

```csharp
    /// rồi hỏi lại. Hiện thực loopback hiện tại không bao giờ trả 0 (resampler đọc đầy bằng
    /// silence), nhưng hiện thực micro thật cho chiều dịch ngược thì có.
```

bằng:

```csharp
    /// rồi hỏi lại. <c>CaptureSource</c> không bao giờ trả 0 (resampler đọc đầy bằng silence), ở
    /// cả loopback lẫn mic thật; hợp đồng vẫn giữ để hiện thực khác không bị ràng buộc.
```

`src/LiveTranslate/Audio/TranslateStreamPlayer.cs:74` — đổi `// Xem chú thích cùng chỗ ở LoopbackSource.Stop().` thành `// Xem chú thích cùng chỗ ở CaptureSource.Stop().`

- [ ] **Step 5: Sửa chỗ gọi trong `Program.cs` và `TrayApp.cs`**

`src/LiveTranslate/Program.cs`:
- `DeviceLookup.FindRender(enumerator, match)` → `DeviceLookup.Find(enumerator, DataFlow.Render, match)`
- `DeviceLookup.ActiveRenderNames(enumerator)` → `DeviceLookup.ActiveNames(enumerator, DataFlow.Render)`

(`Program.cs` đã có `using NAudio.CoreAudioApi;` vì dùng `MMDeviceEnumerator`; nếu build báo thiếu `DataFlow` thì thêm dòng đó.)

`src/LiveTranslate/TrayApp.cs` — mọi chỗ, không đổi gì khác:
- `private LoopbackSource? _source;` → `private CaptureSource? _source;`
- `_source = new LoopbackSource(captureDevice);` → `_source = new CaptureSource(captureDevice, loopback: true);`
- `DeviceLookup.FindRender(enumerator, X)` (3 chỗ: hai trong `Start`, một trong `CheckDevices`) → `DeviceLookup.Find(enumerator, DataFlow.Render, X)`
- `DeviceLookup.ActiveRenderNames(enumerator)` (2 chỗ: `FillDeviceMenu`, `NotFound`) → `DeviceLookup.ActiveNames(enumerator, DataFlow.Render)`
- Comment trong `CheckDevices`: `mà LoopbackSource đang` → `mà CaptureSource đang`

- [ ] **Step 6: Không còn tên cũ**

Run: `grep -rn "LoopbackSource\|FindRender\|ActiveRenderNames" src tests`
Expected: không in gì.

- [ ] **Step 7: Build + test**

Run: `dotnet build --nologo -v q && dotnet test --nologo -v q`
Expected: 0 error; LiveTranslate.Tests **116** xanh, VirtualMicTts.Tests 168. `git diff 03ca547 -- tests | grep '^-[^-]'` không in gì.

- [ ] **Step 8: Commit**

```bash
git add src/LiveTranslate/Audio src/LiveTranslate/Program.cs src/LiveTranslate/TrayApp.cs
git commit -m "refactor: LoopbackSource thanh CaptureSource bat duoc ca mic that, DeviceLookup theo DataFlow

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 7: Phím push-to-talk trong engine, nhả phím thì gửi 1s số 0

Spike (Task 0, `2026-10-12-live-translate-speak-spike-run.txt`): `audioStreamEnd` không có tác dụng trên model `live-translate`, còn 1s số 0 gửi đúng nhịp thì đẩy ra trọn câu cuối. Không đẩy thì đuôi câu bị giữ lại và **rò sang đầu lượt nói sau** (kể cả 3 phút sau). Vì thế cổng phím có thêm pha `Flush`, test kín; engine chỉ là dây nối.

**Files:**
- Modify: `src/LiveTranslate/Core/PushToTalkGate.cs` (thêm `Flush`, tham số `flush`)
- Create: `tests/LiveTranslate.Tests/PushToTalkGateFlushTests.cs`
- Create: `src/LiveTranslate/Input/KeyState.cs`
- Modify: `src/LiveTranslate/TranslateEngine.cs` (trường, hàm dựng, `RunAsync`, `PumpSendAsync`)

**Interfaces:**
- Consumes: `PushToTalkGate`, `TalkDecision` (Task 1).
- Produces: `TalkDecision.Flush`; `PushToTalkGate(TimeSpan tail, TimeSpan flush = default)`; `internal static class LiveTranslate.Input.KeyState { public static bool IsDown(Keys key); }`; hàm dựng `TranslateEngine(AppSettings settings, IAudioChunkSource source, IAudioSink sink, TranscriptLog log, Action<string> status, Func<bool>? talkHeld = null, int tailMs = 0)` — Task 8 dùng.

- [ ] **Step 1: Test pha `Flush` (đỏ)**

`tests/LiveTranslate.Tests/PushToTalkGateFlushTests.cs` (file MỚI; `PushToTalkGateTests.cs` của Task 1 không sửa — với `flush = 0` hành vi phải y như cũ):

```csharp
using LiveTranslate.Core;
using Xunit;

namespace LiveTranslate.Tests;

public class PushToTalkGateFlushTests
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static PushToTalkGate Gate(int tailMs = 300, int flushMs = 1000) => new(Ms(tailMs), Ms(flushMs));

    [Fact]
    public void Het_duoi_thi_flush_du_thoi_gian_roi_moi_het_luot()
    {
        var gate = Gate();
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(100)));      // mốc nhả
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(399)));      // còn trong đuôi
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(400)));     // hết đuôi
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(1399)));    // còn trong 1000 ms flush
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(1400)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(1500)));
    }

    [Fact]
    public void Giu_lai_giua_flush_thi_tiep_tuc_luot_cu_va_luot_sau_van_flush()
    {
        var gate = Gate();
        gate.Next(true, Ms(0));
        gate.Next(false, Ms(100));
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(500)));
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(600)));       // giữ lại: cùng lượt
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(700)));      // mốc nhả MỚI
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(1000)));
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(2000)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(2100)));
    }

    [Fact]
    public void Duoi_bang_khong_thi_flush_ngay_khi_nha()
    {
        var gate = Gate(tailMs: 0, flushMs: 200);
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(100)));
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(299)));
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(300)));
    }
}
```

Run: `dotnet test --nologo -v q --filter "FullyQualifiedName~PushToTalkGateFlushTests"`
Expected: lỗi biên dịch — `'TalkDecision' does not contain a definition for 'Flush'`.

- [ ] **Step 2: Thêm pha `Flush` vào `PushToTalkGate`**

Trong `src/LiveTranslate/Core/PushToTalkGate.cs`:

(a) Trong `enum TalkDecision`, giữa `Send` và `EndTurn` thêm:

```csharp
    /// <summary>
    /// Gửi chunk TOÀN SỐ 0 thay cho chunk này (bỏ qua <see cref="EnergyGate"/>): đẩy server trả
    /// nốt câu cuối. Không bao giờ gửi tiếng mic thật trong pha này.
    /// </summary>
    Flush,
```

và đổi summary của `EndTurn` thành `/// <summary>Bỏ chunk này: lượt nói vừa hết. Đúng một lần sau mỗi lượt.</summary>`.

(b) Trong `<remarks>` của lớp, thay câu về `EndTurn` (bắt đầu `Có <see cref="TalkDecision.EndTurn"/> vì dừng gửi đột ngột…`, hết ở `…xem spec chiều nói §4.2 và kết quả spike.`) bằng:

```csharp
/// Có pha <see cref="TalkDecision.Flush"/> vì dừng gửi đột ngột thì server giữ câu cuối lại chờ
/// thêm tiếng — và trả nó ra ở ĐẦU lượt sau. <c>audioStreamEnd</c> không có tác dụng trên model
/// live-translate; im lặng thật thì có. Xem spec chiều nói §4.2 và kết quả spike.
```

(c) Thay trường + hàm dựng:

```csharp
    private readonly TimeSpan _tail;
```
```csharp
    public PushToTalkGate(TimeSpan tail) => _tail = tail;
```

bằng:

```csharp
    private readonly TimeSpan _tail;
    private readonly TimeSpan _flush;
```
```csharp
    /// <param name="flush">Thời gian gửi số 0 sau đuôi. 0 = báo hết lượt ngay khi hết đuôi.</param>
    public PushToTalkGate(TimeSpan tail, TimeSpan flush = default)
    {
        _tail = tail;
        _flush = flush;
    }
```

(d) Trong `Next`, thay:

```csharp
        _releasedAt ??= now;
        if (now - _releasedAt.Value < _tail) return TalkDecision.Send;
```

bằng:

```csharp
        _releasedAt ??= now;
        var sinceRelease = now - _releasedAt.Value;
        if (sinceRelease < _tail) return TalkDecision.Send;
        if (sinceRelease < _tail + _flush) return TalkDecision.Flush;
```

Run: `dotnet test --nologo -v q --filter "FullyQualifiedName~PushToTalkGate"`
Expected: 9 xanh (6 cũ + 3 mới).

- [ ] **Step 3: Tạo `KeyState`**

`src/LiveTranslate/Input/KeyState.cs` (mẫu P/Invoke giống `src/VirtualMicTts/Input/Win32ModifierKeyProbe.cs`):

```csharp
using System.Runtime.InteropServices;

namespace LiveTranslate.Input;

/// <summary>
/// Phím có đang bị giữ không, hỏi thẳng trạng thái bàn phím vật lý.
/// </summary>
/// <remarks>
/// GetAsyncKeyState gọi được từ thread bất kỳ và không cần message loop hay đăng ký hotkey, nên
/// vòng gửi của engine hỏi được mỗi 100 ms. Đổi lại phím KHÔNG bị nuốt: nó vẫn tới app đang focus.
/// </remarks>
internal static class KeyState
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    /// <summary>Bit cao = đang giữ. Bit thấp ("đã nhấn từ lần hỏi trước") không đáng tin, bỏ qua.</summary>
    public static bool IsDown(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;
}
```

- [ ] **Step 4: Hàm dựng engine nhận `talkHeld` và `tailMs`**

Trong `src/LiveTranslate/TranslateEngine.cs`:

(a) Sau `private readonly Action<string> _status;` thêm:

```csharp
    private readonly Func<bool>? _talkHeld;
    private readonly TimeSpan _tail;

    /// <summary>
    /// Sau đuôi nhả phím, gửi chừng này số 0 đúng nhịp để server trả nốt câu cuối. 1000 ms là giá
    /// trị đã đo (spike chiều nói): ra trọn câu sau ~1,9s; <c>audioStreamEnd</c> thì không.
    /// </summary>
    private static readonly TimeSpan FlushAfterTalk = TimeSpan.FromMilliseconds(1000);
```

(b) Thay hàm dựng:

```csharp
    public TranslateEngine(AppSettings settings, IAudioChunkSource source, IAudioSink sink,
                           TranscriptLog log, Action<string> status)
    {
        _settings = settings;
        _source = source;
        _sink = sink;
        _log = log;
        _status = status;
    }
```

bằng:

```csharp
    /// <param name="talkHeld">Phím push-to-talk có đang giữ không. null = gửi liên tục, đúng hành
    /// vi chiều nghe; khác null = chỉ gửi trong lượt nói, xem <see cref="PushToTalkGate"/>.</param>
    /// <param name="tailMs">Đuôi sau khi nhả phím. Chỉ có nghĩa khi <paramref name="talkHeld"/> khác null.</param>
    public TranslateEngine(AppSettings settings, IAudioChunkSource source, IAudioSink sink,
                           TranscriptLog log, Action<string> status,
                           Func<bool>? talkHeld = null, int tailMs = 0)
    {
        _settings = settings;
        _source = source;
        _sink = sink;
        _log = log;
        _status = status;
        _talkHeld = talkHeld;
        _tail = TimeSpan.FromMilliseconds(tailMs);
    }
```

- [ ] **Step 5: `RunAsync` tạo cổng phím một lần cho cả buổi**

Trong `RunAsync`, sau dòng `var stopwatch = Stopwatch.StartNew();` thêm:

```csharp

        // Tạo MỘT lần ngoài vòng phiên: giữ phím qua mốc xoay phiên 510s vẫn là cùng một lượt nói.
        var ptt = _talkHeld is null ? null : new PushToTalkGate(_tail, FlushAfterTalk);
```

và đổi lời gọi

```csharp
                await PumpSendAsync(session, clock, gate, pacer, chunk, receiving, stopwatch, ct)
                    .ConfigureAwait(false);
```

thành

```csharp
                await PumpSendAsync(session, clock, gate, ptt, pacer, chunk, receiving, stopwatch, ct)
                    .ConfigureAwait(false);
```

- [ ] **Step 6: `PumpSendAsync` hỏi phím trước `EnergyGate`**

Đổi chữ ký:

```csharp
    private async Task PumpSendAsync(LiveSession session, SessionClock clock, EnergyGate gate,
                                     WirePacer pacer, byte[] chunk, Task receiving,
                                     Stopwatch stopwatch, CancellationToken ct)
```

thành:

```csharp
    private async Task PumpSendAsync(LiveSession session, SessionClock clock, EnergyGate gate,
                                     PushToTalkGate? ptt, WirePacer pacer, byte[] chunk,
                                     Task receiving, Stopwatch stopwatch, CancellationToken ct)
```

Rồi thay:

```csharp
            pacer.Produced(read);

            if (!gate.ShouldSend(chunk.AsSpan(0, read), stopwatch.Elapsed)) continue;
```

bằng:

```csharp
            pacer.Produced(read);

            // Hỏi phím SAU khi đã đọc: không giữ phím vẫn phải đọc, không thì buffer 10 giây của
            // CaptureSource tích tiếng cũ và lần nhấn sau gửi câu lẩm bẩm của mấy giây trước.
            var flush = false;
            if (ptt is not null)
            {
                var decision = ptt.Next(_talkHeld!(), stopwatch.Elapsed);
                if (decision == TalkDecision.Drop) continue;

                if (decision == TalkDecision.EndTurn)
                {
                    Log(stopwatch, "nhả phím — hết lượt");
                    continue;
                }

                if (decision == TalkDecision.Flush)
                {
                    // Xoá tiếng mic vừa đọc: pha này gửi im lặng THẬT, không lọt tiếng nào sau khi
                    // nhả phím. Bỏ qua EnergyGate — nó sẽ chặn chunk số 0 và làm lệch hangover.
                    Array.Clear(chunk, 0, read);
                    flush = true;
                }
            }

            if (!flush && !gate.ShouldSend(chunk.AsSpan(0, read), stopwatch.Elapsed)) continue;
```

Mỗi lần đọc gửi đúng một chunk số 0, theo nhịp `WirePacer` của vòng — KHÔNG gửi dồn 10 chunk một lúc (spike đo trên luồng đúng nhịp). `talkHeld == null` (chiều nghe) thì khối mới bị bỏ qua hoàn toàn — hành vi cũ nguyên vẹn.

- [ ] **Step 7: Build + test**

Run: `dotnet build --nologo -v q && dotnet test --nologo -v q`
Expected: 0 error; LiveTranslate.Tests **118** xanh, VirtualMicTts.Tests 168. `git diff 03ca547 -- tests | grep '^-[^-]'` không in gì.

- [ ] **Step 8: Commit**

```bash
git add src/LiveTranslate/Core/PushToTalkGate.cs tests/LiveTranslate.Tests/PushToTalkGateFlushTests.cs src/LiveTranslate/Input/KeyState.cs src/LiveTranslate/TranslateEngine.cs
git commit -m "feat: engine nhan phim push-to-talk, nha phim thi gui 1s so 0

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 8: `TranslationRun` + `TrayApp` hai chiều + README

**Files:**
- Create: `src/LiveTranslate/TranslationRun.cs`
- Modify: `src/LiveTranslate/TrayApp.cs` (thay toàn bộ)
- Modify: `README.md` (thêm mục trước `## Phát triển`)

**Interfaces:**
- Consumes: `CaptureSource(MMDevice, bool)`, `DeviceLookup.Find/ActiveNames(…, DataFlow, …)` (Task 6); `TranslateEngine(…, Func<bool>? talkHeld, int tailMs)`, `KeyState.IsDown(Keys)` (Task 7); `TranscriptLog.Create(dir, now, suffix)` (Task 3); `AppSettings.Speak`, `SpeakSettings.ApplyTo`, `.PushToTalkKey`, `.PushToTalkTailMs` (Task 4); `SettingsWriter.PatchDeviceMatch(json, "speak.capture", name)` (Task 5).
- Produces: `internal sealed class TranslationRun : IDisposable` với `TranslationRun(string logSuffix, string keyPrefix, bool loopback, string logDirectory, Control marshaller, Action<string> status, Action<string?> ended)`, `bool Running`, `string? Start(AppSettings settings, Func<bool>? talkHeld = null, int tailMs = 0)`, `void Stop()`, `static string NotFound(MMDeviceEnumerator, DataFlow, string key, string match)`.

- [ ] **Step 1: Tạo `TranslationRun`**

Mọi chú thích về race chuyển nguyên từ `TrayApp` sang, không viết lại.

`src/LiveTranslate/TranslationRun.cs`:

```csharp
using LiveTranslate.Audio;
using LiveTranslate.Config;
using NAudio.CoreAudioApi;

namespace LiveTranslate;

/// <summary>
/// Vòng đời của MỘT chiều dịch: mượn thiết bị, chạy engine, trả lại. Tách khỏi <see cref="TrayApp"/>
/// để có hai instance — chiều nghe và chiều nói — bật, tắt và tự chết độc lập với nhau.
/// </summary>
internal sealed class TranslationRun : IDisposable
{
    private readonly string _logSuffix;
    private readonly string _keyPrefix;
    private readonly bool _loopback;
    private readonly string _logDirectory;
    private readonly Control _marshaller;
    private readonly Action<string> _status;
    private readonly Action<string?> _ended;

    private CancellationTokenSource? _cancel;
    private Task? _running;
    private TranscriptLog? _log;
    private CaptureSource? _source;
    private TranslateStreamPlayer? _sink;
    private TranslateEngine? _engine;
    private bool _disposed;

    /// <param name="logSuffix">Hậu tố file transcript: "nghe" / "noi".</param>
    /// <param name="keyPrefix">Tiền tố khoá cấu hình trong thông điệp lỗi: "" / "speak.".</param>
    /// <param name="loopback">true: bắt loopback một thiết bị PHÁT (chiều nghe). false: thu mic.</param>
    /// <param name="marshaller">Control có handle, để đưa lời gọi từ thread engine về thread UI.</param>
    /// <param name="status">Trạng thái ngắn cho tooltip. Gọi được từ thread bất kỳ.</param>
    /// <param name="ended">Lần chạy TỰ kết thúc (không phải do <see cref="Stop"/>); đối số là lý do
    /// hỏng hoặc null. Luôn gọi trên thread UI.</param>
    public TranslationRun(string logSuffix, string keyPrefix, bool loopback, string logDirectory,
                          Control marshaller, Action<string> status, Action<string?> ended)
    {
        _logSuffix = logSuffix;
        _keyPrefix = keyPrefix;
        _loopback = loopback;
        _logDirectory = logDirectory;
        _marshaller = marshaller;
        _status = status;
        _ended = ended;
    }

    public bool Running => _running is { IsCompleted: false };

    /// <returns>Thông điệp lỗi cho người dùng, hoặc null nếu đã bật.</returns>
    /// <remarks>KHÔNG tự kiểm cấu hình: <see cref="TrayApp"/> gọi <c>ValidateBeforeStart</c> trước.</remarks>
    public string? Start(AppSettings settings, Func<bool>? talkHeld = null, int tailMs = 0)
    {
        // Lần chạy trước có thể đã TỰ chết (TranslateEngine.Fail: hết quota, hoặc nối lại thất
        // bại đủ số lần) mà Finished chưa kịp chạy: Running thành false ngay khi Task hoàn tất,
        // còn Finished phải đi vòng qua thread UI. Bấm nút đúng trong khoảng hở đó mà không dọn
        // trước thì hai MMDevice, file log và CancellationTokenSource của lần cũ bị ghi đè mất
        // tham chiếu — không ai dispose chúng nữa cho tới khi tắt app.
        Cleanup();

        using var enumerator = new MMDeviceEnumerator();

        // Chiều nghe bắt loopback, tức là bắt cái đang PHÁT ra một endpoint; chiều nói thu mic.
        var flow = _loopback ? DataFlow.Render : DataFlow.Capture;

        var captureDevice = DeviceLookup.Find(enumerator, flow, settings.CaptureDeviceMatch);
        if (captureDevice is null)
            return NotFound(enumerator, flow, _keyPrefix + "capture.deviceMatch", settings.CaptureDeviceMatch);

        var outputDevice = DeviceLookup.Find(enumerator, DataFlow.Render, settings.OutputDeviceMatch);
        if (outputDevice is null)
        {
            captureDevice.Dispose();
            return NotFound(enumerator, DataFlow.Render, _keyPrefix + "output.deviceMatch", settings.OutputDeviceMatch);
        }

        // SettingsValidator kiểm hai CHUỖI khớp. Đây là phép kiểm thật: hai chuỗi khác nhau vẫn có
        // thể phân giải về cùng một thiết bị, và khi đó bản dịch tự quay vào đầu vào thành vòng lặp.
        // Chỉ chiều nghe cần: chiều nói tìm mic trong danh sách THU, không thể trùng thiết bị PHÁT.
        if (_loopback && string.Equals(captureDevice.FriendlyName, outputDevice.FriendlyName, StringComparison.Ordinal))
        {
            var name = captureDevice.FriendlyName;
            captureDevice.Dispose();
            outputDevice.Dispose();
            return $"Cả hai chuỗi khớp đều trỏ về \"{name}\".\n\n"
                 + "Bản dịch sẽ bị bắt lại rồi dịch tiếp, thành vòng lặp vô hạn. "
                 + "Sửa capture.deviceMatch hoặc output.deviceMatch trong settings.json.";
        }

        try
        {
            _source = new CaptureSource(captureDevice, _loopback);
            _sink = new TranslateStreamPlayer(outputDevice);
            _log = TranscriptLog.Create(_logDirectory, DateTime.Now, _logSuffix);

            // Giữ engine lại chứ không để nó là biến cục bộ: Finished phải đọc được
            // FailureReason để biết engine tự chết vì lý do gì.
            _engine = new TranslateEngine(settings, _source, _sink, _log, _status, talkHeld, tailMs);
            _cancel = new CancellationTokenSource();
            _running = _engine.RunAsync(_cancel.Token);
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
            return $"Không mở được thiết bị âm thanh.\n\n{ex.Message}";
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

        _status("Đang dịch");
        return null;
    }

    /// <summary>Một lần chạy tự kết thúc, không phải do người dùng bấm Tắt.</summary>
    private void Finished(Task started, Task done)
    {
        // Người dùng đã bấm Tắt rồi thì Stop() dọn xong và đặt _running = null. So sánh tham
        // chiếu chứ không chỉ kiểm null: một lần chạy cũ không được dọn nhầm lần chạy mới.
        if (!ReferenceEquals(_running, started)) return;

        // Hai đường hỏng khác nhau. Task fault là ngoại lệ không ai bắt; còn engine tự dừng có
        // chủ đích qua Fail() — hết quota, nối lại thất bại, thiết bị ngắt — thì kết thúc BÌNH
        // THƯỜNG nên done.Exception là null. Phải đọc FailureReason TRƯỚC Stop(), vì Stop() gọi
        // Cleanup() và Cleanup() bỏ _engine đi.
        var reason = done.Exception is not null
            ? done.Exception.GetBaseException().Message
            : _engine?.FailureReason;

        Stop();

        // Sau Stop(), vì Stop() vừa đặt trạng thái thành "Đã tắt". Thứ cuối cùng người dùng nhìn
        // thấy phải là lý do hỏng — họ đang NGHE chứ không nhìn khay hệ thống, nên hộp thoại do
        // _ended hiện; tooltip chỉ là dấu vết.
        if (reason is not null) _status("Lỗi: " + reason);
        _ended(reason);
    }

    public void Stop()
    {
        _cancel?.Cancel();

        // Đợi có giới hạn: engine đang ở trong await mạng thì không nên treo cả UI vì nó.
        try { _running?.Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { /* huỷ giữa chừng là đường thoát bình thường */ }

        Cleanup();
        _status("Đã tắt");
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
        _engine = null;
    }

    internal static string NotFound(MMDeviceEnumerator enumerator, DataFlow flow, string key, string match) =>
        $"Không tìm thấy thiết bị nào khớp {key} = \"{match}\".\n\nMáy đang có:\n  "
        + string.Join("\n  ", DeviceLookup.ActiveNames(enumerator, flow))
        + "\n\nApp KHÔNG tự chọn thiết bị khác: đổ bản dịch ra loa ngoài giữa cuộc họp "
        + "là hỏng theo cách tệ nhất.";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (Running) Stop();

        // Engine đã tự dừng mà Finished chưa kịp chạy thì Stop() ở trên không chạy, và nguồn/
        // đích/log vẫn còn treo đó. Cleanup() gọi được cả khi chẳng còn gì để dọn.
        Cleanup();
    }
}
```

- [ ] **Step 2: Thay toàn bộ `TrayApp.cs`**

`src/LiveTranslate/TrayApp.cs`:

```csharp
using LiveTranslate.Audio;
using LiveTranslate.Config;
using LiveTranslate.Input;
using NAudio.CoreAudioApi;

namespace LiveTranslate;

public sealed class TrayApp : IDisposable
{
    private const string Title = "LiveTranslate";

    private readonly string _settingsPath;
    private readonly string _logDirectory;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _listenToggle;
    private readonly ToolStripMenuItem _speakToggle;

    /// <summary>Control ẩn chỉ để marshal lời gọi từ thread engine về thread UI.</summary>
    private readonly Control _marshaller = new();

    private readonly TranslationRun _listen;
    private readonly TranslationRun _speak;

    private AppSettings _settings;
    private string _listenStatus = "Đã tắt";
    private string _speakStatus = "chưa cấu hình";
    private bool _disposed;

    public TrayApp(string settingsPath)
    {
        _settingsPath = settingsPath;
        _logDirectory = Path.Combine(Path.GetDirectoryName(settingsPath) ?? ".", "logs");
        _settings = AppSettings.Default;

        // Buộc tạo handle NGAY, trên thread UI. Không có handle thì InvokeRequired trả false
        // và lời gọi từ thread engine sẽ đụng thẳng vào UI.
        _ = _marshaller.Handle;

        _listen = new TranslationRun("nghe", "", loopback: true, _logDirectory, _marshaller,
                                     text => SetStatus(listen: true, text),
                                     reason => Ended(listen: true, reason));
        _speak = new TranslationRun("noi", "speak.", loopback: false, _logDirectory, _marshaller,
                                    text => SetStatus(listen: false, text),
                                    reason => Ended(listen: false, reason));

        _listenToggle = new ToolStripMenuItem("Bật dịch nghe", null, (_, _) => ToggleListen());
        _speakToggle = new ToolStripMenuItem("Bật dịch nói", null, (_, _) => ToggleSpeak());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_listenToggle);
        menu.Items.Add(DeviceMenu("Bắt từ", DataFlow.Render, "capture", () => _settings.CaptureDeviceMatch, _listen));
        menu.Items.Add(DeviceMenu("Phát ra", DataFlow.Render, "output", () => _settings.OutputDeviceMatch, _listen));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_speakToggle);
        // Hai submenu này luôn bật kể cả khi chưa có mục speak: chọn mic ở đây chính là cách
        // nhanh nhất để TẠO mục speak (SettingsWriter tạo mục lồng khi chưa có).
        menu.Items.Add(DeviceMenu("Mic", DataFlow.Capture, "speak.capture",
                                  () => _settings.Speak?.CaptureDeviceMatch ?? "", _speak));
        menu.Items.Add(DeviceMenu("Phát vào", DataFlow.Render, "speak.output",
                                  () => _settings.Speak?.OutputDeviceMatch ?? "", _speak));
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
        UpdateToggles();
    }

    /// <summary>
    /// Một submenu liệt kê thiết bị, dựng lại mỗi lần mở.
    /// </summary>
    /// <remarks>
    /// Dựng lại chứ không dựng một lần lúc khởi động: người dùng cắm tai nghe vào giữa cuộc họp
    /// là chuyện thường, và một danh sách đóng băng từ lúc mở app sẽ không có nó.
    ///
    /// "Bắt từ" liệt kê thiết bị PHÁT. Nghe ngược đời, nhưng đúng: chiều nghe bắt loopback, tức là
    /// bắt cái đang được phát ra một endpoint — xem đặc tả v1 mục 3.1. "Mic" thì liệt kê thiết bị THU.
    /// </remarks>
    private ToolStripMenuItem DeviceMenu(string title, DataFlow flow, string section,
                                         Func<string> current, TranslationRun owner)
    {
        var parent = new ToolStripMenuItem(title);

        // Phải có sẵn một mục thì WinForms mới vẽ mũi tên và mới bắn DropDownOpening.
        parent.DropDownItems.Add(new ToolStripMenuItem("…") { Enabled = false });
        parent.DropDownOpening += (_, _) => FillDeviceMenu(parent, flow, section, current(), owner);

        return parent;
    }

    private void FillDeviceMenu(ToolStripMenuItem parent, DataFlow flow, string section,
                                string current, TranslationRun owner)
    {
        parent.DropDownItems.Clear();

        using var enumerator = new MMDeviceEnumerator();
        foreach (var name in DeviceLookup.ActiveNames(enumerator, flow))
        {
            parent.DropDownItems.Add(new ToolStripMenuItem(name, null, (_, _) => PickDevice(owner, section, name))
            {
                // So bằng Contains chứ không bằng nhau: deviceMatch là CHUỖI CON, đúng luật của
                // DeviceMatcher. "Headphones" phải tích được ở "Headphones (AB13X USB Audio)".
                // Chuỗi rỗng (chưa chọn mic) thì Contains đúng với mọi tên — không tích gì cả.
                Checked = current.Length > 0 && name.Contains(current, StringComparison.OrdinalIgnoreCase),
            });
        }

        if (parent.DropDownItems.Count == 0)
            parent.DropDownItems.Add(new ToolStripMenuItem("(không có thiết bị nào)") { Enabled = false });
    }

    private void PickDevice(TranslationRun owner, string section, string deviceName)
    {
        // Chỉ chặn khi CHÍNH chiều này đang chạy; đổi mic chiều nói lúc chiều nghe đang dịch là hợp lệ.
        if (owner.Running)
        {
            Warn("Chiều này đang dịch dở. Tắt nó trước rồi mới đổi thiết bị.");
            return;
        }

        string patched;
        AppSettings loaded;
        try
        {
            patched = SettingsWriter.PatchDeviceMatch(File.ReadAllText(_settingsPath), section, deviceName);

            // Thử nạp TRƯỚC khi ghi. Nạp là nơi luật chạy — hai deviceMatch trùng nhau chẳng hạn.
            // Ghi trước rồi mới biết bị từ chối thì file trên đĩa và cấu hình trong bộ nhớ lệch
            // nhau, và lần khởi động sau app không bật được mà không rõ vì sao.
            loaded = SettingsLoader.FromJson(patched);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Warn($"Không đổi được thiết bị, giữ nguyên cấu hình cũ.\n\n{ex.Message}");
            return;
        }

        try
        {
            File.WriteAllText(_settingsPath, patched);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn($"Không ghi được settings.json.\n\n{ex.Message}");
            return;
        }

        // Gán thẳng chứ không gọi Reload(): Reload từ chối khi một trong hai chiều đang chạy, mà
        // đổi thiết bị của chiều đang TẮT trong lúc chiều kia chạy là hợp lệ. Chiều đang chạy vẫn
        // giữ bản cấu hình nó nhận lúc bật.
        _settings = loaded;
        if (!_speak.Running) SetStatus(listen: false, SpeakIdleStatus());
        UpdateToggles();
    }

    private void ToggleListen()
    {
        string? error = null;
        if (_listen.Running) _listen.Stop();
        else error = SettingsValidator.ValidateBeforeStart(_settings) ?? _listen.Start(_settings);

        UpdateToggles();
        if (error is not null) Warn(error);
    }

    private void ToggleSpeak()
    {
        string? error = null;
        if (_speak.Running)
        {
            _speak.Stop();
        }
        else if (_settings.Speak is { } sp)
        {
            var key = sp.PushToTalkKey;
            error = SettingsValidator.ValidateBeforeStart(_settings)
                    ?? _speak.Start(sp.ApplyTo(_settings), () => KeyState.IsDown(key), sp.PushToTalkTailMs);
        }

        UpdateToggles();
        if (error is not null) Warn(error);
    }

    private void UpdateToggles()
    {
        _listenToggle.Text = _listen.Running ? "Tắt dịch nghe" : "Bật dịch nghe";

        var sp = _settings.Speak;
        _speakToggle.Text = _speak.Running ? "Tắt dịch nói"
                          : sp is null ? "Bật dịch nói (chưa cấu hình)"
                          : $"Bật dịch nói (giữ {sp.PushToTalkKey})";

        // Đang chạy thì luôn tắt được, kể cả khi cấu hình vừa nạp lại không còn mục speak.
        _speakToggle.Enabled = _speak.Running || sp is not null;
    }

    /// <summary>Một chiều TỰ dừng. Luôn chạy trên thread UI.</summary>
    private void Ended(bool listen, string? reason)
    {
        UpdateToggles();
        if (reason is null) return;

        // Chiều nói dừng = người dùng câm trong cuộc họp: app họp chỉ nghe CABLE-A Output, giờ là
        // im lặng, và không có đường vòng. Phải nói thẳng việc cần làm.
        Warn(listen
            ? $"Dịch nghe đã dừng.\n\n{reason}"
            : $"Dịch nói đã dừng.\n\n{reason}\n\n"
              + "Bạn đang bị câm trong cuộc họp — đổi mic của app họp về mic thật.");
    }

    private void Reload()
    {
        if (_listen.Running || _speak.Running)
        {
            Warn("Đang dịch dở. Tắt cả hai chiều rồi mới tải lại cấu hình.");
            return;
        }

        try
        {
            _settings = SettingsLoader.Load(_settingsPath);
        }
        catch (InvalidOperationException ex)
        {
            // Giữ nguyên cấu hình đang chạy được thay vì rơi về mặc định: mặc định có thể
            // trỏ sai thiết bị của máy này.
            Warn($"Không tải được cấu hình, giữ nguyên cấu hình cũ.\n\n{ex.Message}");
            return;
        }

        // Không còn dòng "Đã tải lại cấu hình": tooltip giờ chở trạng thái của CẢ HAI chiều trong
        // 63 ký tự. Cả hai đều đang tắt (đã kiểm ở trên), nên đặt lại cả hai.
        SetStatus(listen: true, "Đã tắt");
        SetStatus(listen: false, SpeakIdleStatus());
        UpdateToggles();
    }

    private string SpeakIdleStatus() => _settings.Speak is null ? "chưa cấu hình" : "Đã tắt";

    private void CheckDevices()
    {
        if (_listen.Running)
        {
            // Phép đo mở một client loopback THỨ HAI trên đúng endpoint mà CaptureSource đang
            // giữ, và nó khoá thread UI 8 giây. Đang dịch thì không được đụng vào.
            Warn("Đang dịch dở. Tắt dịch nghe trước rồi mới kiểm tra thiết bị.");
            return;
        }

        using var enumerator = new MMDeviceEnumerator();
        var device = DeviceLookup.Find(enumerator, DataFlow.Render, _settings.CaptureDeviceMatch);

        if (device is null)
        {
            Warn(TranslationRun.NotFound(enumerator, DataFlow.Render, "capture.deviceMatch", _settings.CaptureDeviceMatch));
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

    private void SetStatus(bool listen, string text)
    {
        // Gọi được từ thread của engine, mà NotifyIcon.Text chỉ đụng được từ thread UI.
        // NotifyIcon không phải Control nên tự nó không marshal được — _marshaller là cách
        // chuẩn của WinForms để đưa lời gọi về đúng thread.
        if (_marshaller.InvokeRequired)
        {
            _marshaller.BeginInvoke(() => SetStatus(listen, text));
            return;
        }

        if (listen) _listenStatus = text;
        else _speakStatus = text;

        // NotifyIcon.Text giới hạn 63 ký tự; dài hơn là ném ArgumentException. Lỗi dài bị cắt ở
        // đây nhưng vẫn đầy đủ trong hộp thoại.
        var full = $"{Title} — Nghe: {_listenStatus} · Nói: {_speakStatus}";
        _icon.Text = full.Length <= 63 ? full : full[..63];
    }

    private void Warn(string message) =>
        MessageBox.Show(message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Mỗi chiều tự dừng và tự dọn, kể cả khi engine đã tự chết mà Finished chưa kịp chạy.
        // Phải trước _icon.Dispose(): Stop() đặt trạng thái, và trạng thái ghi vào _icon.
        _listen.Dispose();
        _speak.Dispose();

        _icon.Visible = false;
        _icon.Dispose();
        _marshaller.Dispose();
    }
}
```

- [ ] **Step 3: Build + test**

Run: `dotnet build --nologo -v q && dotnet test --nologo -v q`
Expected: 0 error, 0 warning mới; LiveTranslate.Tests **118** xanh, VirtualMicTts.Tests 168. `git diff 03ca547 -- tests | grep '^-[^-]'` không in gì. `git diff 03ca547 -- src/LiveTranslate/settings.json` không in gì.

- [ ] **Step 4: Chạy thử chiều nghe (không cần VB-CABLE A+B)**

Chạy `dotnet run --project src/LiveTranslate` với `settings.json` hiện tại (không có `speak`) — phải có apiKey; nếu không có key thì chỉ kiểm phần không cần mạng:
- Menu có "Bật dịch nghe", "Bắt từ", "Phát ra", "Bật dịch nói (chưa cấu hình)" bị mờ, "Mic", "Phát vào".
- Tooltip: `LiveTranslate — Nghe: Đã tắt · Nói: chưa cấu hình`.
- "Mic" liệt kê thiết bị THU; "Bắt từ" liệt kê thiết bị PHÁT như cũ.
- Có key: bật dịch nghe, nghe một video tiếng Anh qua `CABLE Input`, bản dịch ra tai nghe; file log mới tên `…_nghe.log`.

Không chọn thiết bị trong menu ở bước này nếu không muốn `settings.json` bị sửa (bản trong `bin/` là bản copy, bản gốc ở `src/` không bị đụng).

- [ ] **Step 5: Thêm mục README**

Trong `README.md`, ngay TRƯỚC dòng `## Phát triển`, thêm:

````markdown
## LiveTranslate — chiều nói (mic → tiếng Nhật)

Chiều nói dịch tiếng của bạn từ mic thật sang tiếng Nhật rồi bơm vào micro ảo mà app họp nghe.
Chạy song song với chiều nghe, trong cùng một app khay.

**Cần cài thêm VB-CABLE A+B** (sợi VB-CABLE gốc đã dành cho chiều nghe). Định tuyến:

```
App họp loa ra ─▶ CABLE Input ─loopback─▶ [nghe] ─▶ Gemini(vi) ─▶ Headphones
Micro thật ──────────capture───────────▶ [nói]  ─▶ Gemini(ja) ─▶ CABLE-A Input
                                     App họp mic ◀── CABLE-A Output ◀──┘
```

Trong app họp: loa = `CABLE Input`, mic = `CABLE-A Output`.

Bật bằng cách thêm mục `speak` vào `settings.json` (hoặc chọn mic trong menu khay → "Mic",
app tự tạo mục này):

```jsonc
"speak": {
  "targetLanguageCode": "ja",
  "capture": { "deviceMatch": "Microphone (AB13X" },   // mic thật — bắt buộc, không có mặc định
  "output":  { "deviceMatch": "CABLE-A Input" },
  "pushToTalk": { "key": "F8", "tailMs": 300 }
}
```

- **Giữ phím để nói** (mặc định `F8`), nhả ra là câu được dịch nốt. Không giữ thì không gửi gì.
- **Phím KHÔNG bị nuốt**: nó vẫn tới app đang focus. Chọn phím app họp không dùng.
- `pushToTalk.tailMs` — tăng lên nếu mất chữ cuối câu khi nhả phím sớm.
- **Chiều nói dừng = bạn bị câm trong cuộc họp**: app họp chỉ nghe `CABLE-A Output`. Khi app báo
  "Dịch nói đã dừng", đổi mic của app họp về mic thật. Trước buổi quan trọng hãy biết sẵn cách đổi.
- Phiên chiều nói giữ ấm suốt lúc bật: ~172 MB/giờ tải xuống kể cả khi không nói.
- Transcript ghi ở thư mục `logs`, file `…_nghe.log` và `…_noi.log`.

````

- [ ] **Step 6: Commit**

```bash
git add src/LiveTranslate/TranslationRun.cs src/LiveTranslate/TrayApp.cs README.md
git commit -m "feat: TrayApp chay hai chieu dich nghe va noi qua TranslationRun

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

---

### Task 9: Checklist tay (cần VB-CABLE A+B)

Người dùng làm; agent chuẩn bị `settings.json` có `speak` trong `bin/` (KHÔNG sửa `src/LiveTranslate/settings.json`) và đọc log `…_noi.log` để xác nhận.

**Files:** không có thay đổi code. Kết quả ghi vào cuối `docs/superpowers/specs/2026-10-12-live-translate-speak-spike-run.txt` dưới tiêu đề `Checklist tay`.

- [ ] **Step 1:** File `settings.json` cũ, không có `speak`: chiều nghe chạy như trước, nút nói bị mờ.
- [ ] **Step 2:** Chiều nói một mình: giữ phím nói tiếng Việt, nghe tiếng Nhật trên `CABLE-A Output` ("Listen to this device" của Windows hoặc app ghi âm). Nhả phím giữa câu → câu cuối vẫn ra. Câu cuối ra trong ~3s sau khi nhả (1s bù trễ resampler + 1s số 0 — mới đo một lần trong spike), âm tiết cuối KHÔNG bị mất, và KHÔNG rò sang đầu lượt nói sau. Log có `nhả phím — hết lượt`.
- [ ] **Step 3:** Không giữ phím, nói to → không có gì ra `CABLE-A`, `…_noi.log` không có dòng `GỐC`.
- [ ] **Step 4:** Hai chiều cùng lúc trong một cuộc họp thử: không vọng, không dịch ngược tiếng Nhật về tai.
- [ ] **Step 5:** Rút mic giữa chừng → chỉ chiều nói báo lỗi kèm câu "Bạn đang bị câm trong cuộc họp"; chiều nghe chạy tiếp.
- [ ] **Step 6:** Giữ phím qua mốc xoay phiên 510s → không mất đoạn nào trong transcript.
- [ ] **Step 6c:** Bật chiều nói, để yên quá 510s (qua một lần xoay phiên) rồi mới nói → vẫn dịch bình thường.
- [ ] **Step 6d:** Đang bật chiều nói, ngắt mạng 3–5s cho phiên nối lại, rồi nói vài lượt → nhấn phím không gửi tiếng nói từ trước lúc nhấn, nhả phím không cụt cuối câu.
- [ ] **Step 6b:** Mic nhiều hơn 2 kênh (mic array) chạy được qua resampler; mic bị tắt bởi Windows Privacy hoặc mute cứng → báo lỗi rõ, không treo.
- [ ] **Step 7: Commit kết quả**

```bash
git add docs/superpowers/specs/2026-10-12-live-translate-speak-spike-run.txt
git commit -m "docs: ket qua checklist tay chieu noi

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
```

**Lưu ý khi bàn giao:** nếu `speak.capture.deviceMatch` khớp nhầm `CABLE-A Output` (cũng là thiết bị THU), tiếng Nhật quay vòng lại chính chiều nói. Validator không bắt được vì nó nằm trong danh sách THU còn `speak.output` nằm trong danh sách PHÁT — chọn mic bằng tên đủ cụ thể.
