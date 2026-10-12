# Thiết kế: chiều nói — mic thật → tiếng Nhật → micro của app họp

Ngày: 2026-10-12
Trạng thái: thiết kế đã duyệt, spike xong (mục 7), đã hiện thực — còn checklist tay (plan Task 9)
Quan hệ: hiện thực hoá mục 10 của `2026-09-11-live-translate-design.md` (gọi tắt là "spec v1"),
**có thay đổi** so với mục đó — xem 1.2.

## 1. Bối cảnh

Chiều 1 (âm thanh cuộc họp → tiếng Việt vào tai nghe) đã chạy thật và cho kết quả ổn. Chiều 2
cho phép người dùng nói vào mic thật, Gemini dịch sang tiếng Nhật, và app họp nhận tiếng Nhật
đó như thể là micro của người dùng.

### 1.1 Mục tiêu

- Giữ phím để nói; người trong họp nghe bản dịch tiếng Nhật qua micro ảo.
- Chạy song song với chiều 1 trong **cùng một tiến trình, một icon khay**.
- Chiều 1 không đổi hành vi một byte nào. `settings.json` hiện có chạy y nguyên.
- Hai chiều cô lập lỗi: một chiều chết không kéo chiều kia.

### 1.2 Khác với mục 10 của spec v1

| Spec v1 §10 | Bản này | Lý do |
|---|---|---|
| Đích tiếng Anh | Đích **tiếng Nhật** (`ja`), cấu hình được | Nhu cầu thực tế của người dùng |
| Bypass (10.2.3) | **Không làm** | Người dùng chọn bản tối thiểu. Đường thoát là đổi mic trong app họp bằng tay — xem 6 |
| Nghe lại bản dịch (10.2.4) | **Không làm** | Như trên. Transcript vẫn ghi vào log |
| Tái dùng `HotkeyListener` của app TTS | **Không dùng được** | `RegisterHotKey` chỉ báo lúc nhấn, không báo lúc nhả. Xem 4.2 |

Giữ nguyên từ spec v1: push-to-talk (10.2.1), phiên giữ ấm (10.2.2), ngưỡng cổng tách riêng
từng chiều (10.2.5), điều kiện cable thứ hai (10.1).

### 1.3 Ngoài phạm vi

- Bypass, nghe lại bản dịch — như 1.2. Thêm sau là gắn thêm một `IAudioSink`/nhánh trộn,
  không đụng lõi.
- Tổ hợp phím cho push-to-talk (`Ctrl+Space`…). Chỉ một phím đơn — xem 3.
- Đo mic bằng "Kiểm tra thiết bị". Ngưỡng mặc định của chiều nói là 0 nên chưa cần số đo.

## 2. Điều kiện tiên quyết

Máy hiện chỉ có **một** sợi VB-CABLE (`CABLE Input` / `CABLE In 16ch` / `CABLE Output`; đo ở
spec v1 §2.1: `CABLE In 16ch` là cổng vào thứ hai của cùng sợi). Chiều 1 đã chiếm nó.

**Người dùng tự cài VB-CABLE A+B.** Định tuyến:

```
App họp loa ra ─▶ CABLE Input ─loopback─▶ [nghe] ─▶ Gemini(vi) ─▶ Headphones
Micro thật ──────────capture───────────▶ [nói]  ─▶ Gemini(ja) ─▶ CABLE-A Input
                                                                       │
                                     App họp mic ◀── CABLE-A Output ◀──┘
```

App họp: loa = `CABLE Input`, mic = `CABLE-A Output`. Chiều nghe bắt `CABLE Input` nên không
nghe thấy tiếng Nhật của chiều nói — không vòng lặp.

## 3. Cấu hình

Mọi khoá hiện có giữ nguyên nghĩa và trở thành cấu hình của **chiều nghe**. Thêm một mục
`speak` tuỳ chọn:

```jsonc
{
  "apiKey": "", "model": "models/gemini-3.5-live-translate-preview",   // dùng chung
  "targetLanguageCode": "vi", "echoTargetLanguage": true,
  "capture": { "deviceMatch": "CABLE Input" },
  "output":  { "deviceMatch": "Headphones" },
  "gate":    { "threshold": 0.005, "hangoverMs": 600 },
  "session": { "rotateAfterSeconds": 510 },                             // dùng chung

  "speak": {
    "targetLanguageCode": "ja",
    "echoTargetLanguage": true,
    "capture": { "deviceMatch": "Microphone (AB13X" },   // thiết bị THU
    "output":  { "deviceMatch": "CABLE-A Input" },       // thiết bị PHÁT
    "pushToTalk": { "key": "F8", "tailMs": 300 },
    "gate": { "threshold": 0, "hangoverMs": 0 }
  }
}
```

- **Không có `speak`** → `AppSettings.Speak` là `null`, nút "Bật dịch nói" bị mờ. Đây là đường
  tương thích ngược: file của người dùng hiện tại không phải sửa.
- Trường con nào của `speak` vắng thì lấy mặc định trong bảng dưới. Riêng `capture.deviceMatch`
  **không có mặc định** — tên mic khác nhau trên mỗi máy, đoán sai là dịch nhầm thiết bị.

| Khoá | Mặc định | Ghi chú |
|---|---|---|
| `targetLanguageCode` | `ja` | |
| `echoTargetLanguage` | `true` | |
| `capture.deviceMatch` | — | bắt buộc khi có `speak` |
| `output.deviceMatch` | `CABLE-A Input` | |
| `pushToTalk.key` | `F8` | tên trong enum `System.Windows.Forms.Keys` |
| `pushToTalk.tailMs` | `300` | núm chỉnh theo phần cứng thật — xem 4.2 |
| `gate.threshold` | `0` | phím là tín hiệu chính; 0 = giữ phím là gửi hết |
| `gate.hangoverMs` | `0` | |

- **Phím** đọc bằng `Enum.TryParse<Keys>(…, ignoreCase: true)` — giá trị của `Keys` chính là mã
  VK của Win32, nên đưa thẳng vào `GetAsyncKeyState`. Từ chối giá trị có cờ modifier
  (`Keys.Modifiers`) và `Keys.None`. Phím **không bị nuốt**: nó vẫn tới app đang focus, nên phải
  chọn phím app họp không dùng. Ghi điều này trong thông điệp lỗi và README.
- `apiKey`, `model`, `session.rotateAfterSeconds` dùng chung — hai chiều cùng key, cùng model.

### 3.1 Luật kiểm tra mới

Thêm vào `SettingsValidator.Validate`, chỉ khi `Speak` khác null:

1. `speak.targetLanguageCode`, `speak.capture.deviceMatch`, `speak.output.deviceMatch` không rỗng.
2. `speak.gate.threshold` trong 0..1, `speak.gate.hangoverMs` ≥ 0, `speak.pushToTalk.tailMs` ≥ 0.
3. Phím hợp lệ theo luật ở trên.
4. **Chống vòng lặp chéo:** `speak.output` không được `MayResolveToSameDevice` với `capture`
   của chiều nghe. Nếu trùng, tiếng Nhật bơm vào bị chiều nghe bắt lại và dịch về tai người dùng.

Không cần luật `speak.capture` ≠ `speak.output`: một bên là thiết bị thu, một bên là thiết bị
phát, `DeviceLookup` tìm trong hai danh sách khác nhau nên không thể trỏ cùng một endpoint.
Phép kiểm `FriendlyName` trùng nhau ở `TrayApp.Start` chỉ áp cho chiều nghe như hiện tại.

### 3.2 Hình dạng trong code

```csharp
public sealed record SpeakSettings(
    string TargetLanguageCode, bool EchoTargetLanguage,
    string CaptureDeviceMatch, string OutputDeviceMatch,
    Keys PushToTalkKey, int PushToTalkTailMs,
    float GateThreshold, int GateHangoverMs);

public sealed record AppSettings(/* chín trường như cũ */, SpeakSettings? Speak);
```

`TranslateEngine` vẫn nhận `AppSettings`. Chiều nói đưa cho nó một bản dựng bằng with-expression:

```csharp
_settings with {
    TargetLanguageCode = s.TargetLanguageCode, EchoTargetLanguage = s.EchoTargetLanguage,
    CaptureDeviceMatch = s.CaptureDeviceMatch, OutputDeviceMatch = s.OutputDeviceMatch,
    GateThreshold = s.GateThreshold, GateHangoverMs = s.GateHangoverMs, Speak = null }
```

Hàm này nằm trên `SpeakSettings` (`AppSettings ApplyTo(AppSettings shared)`) để test được.

## 4. Thành phần

### 4.1 Đổi trên code hiện có

| File | Thay đổi |
|---|---|
| `Audio/LoopbackSource.cs` → `Audio/CaptureSource.cs` | Hàm dựng `(MMDevice device, bool loopback)`; trường `_capture` đổi kiểu thành `WasapiCapture` (lớp cha của `WasapiLoopbackCapture` trong NAudio). Buffer, resampler, `Fault` giữ nguyên — hai bẫy `ReadFully`/MediaFoundation y hệt nhau ở mic thật. |
| `Audio/DeviceLookup.cs` | `Find(enumerator, DataFlow, match)` và `ActiveNames(enumerator, DataFlow)` thay cho hai hàm `…Render…`. Mọi chỗ gọi cũ (`TrayApp`, `Program.cs`) truyền `DataFlow.Render`. |
| `TranslateEngine.cs` | Tham số tuỳ chọn `Func<bool>? talkHeld` và `int tailMs`. `null` = hành vi chiều 1 nguyên vẹn. Xem 4.2. |
| `TranscriptLog.cs` | `FileNameFor(at, suffix)` và `Create(directory, now, suffix)` → `2026-10-12_093000_nghe.log` / `_noi.log`. Hai chiều bật cùng giây không đè file nhau. |
| `Config/*` | Mục 3. `SettingsWriter.PatchDeviceMatch` nhận đường dẫn chấm: `"speak.capture"`. |
| `TrayApp.cs` | Mục 4.3. |

### 4.2 `PushToTalkGate` — mới, `Core/`, thuần logic

```csharp
public enum TalkDecision { Drop, Send, Flush, EndTurn }

public sealed class PushToTalkGate
{
    public PushToTalkGate(TimeSpan tail, TimeSpan flush = default);
    public TalkDecision Next(bool held, TimeSpan now);
}
```

| Tình huống | Kết quả |
|---|---|
| Đang giữ | `Send` |
| Vừa nhả, chưa quá `tail` | `Send` |
| Đã quá `tail`, chưa quá `tail + flush` | `Flush` — gửi chunk số 0 thay cho tiếng mic |
| Lần đầu tiên quá `tail + flush` sau một lượt có gửi | `EndTurn` (đúng một lần, bỏ chunk) |
| Còn lại (chưa từng giữ, hoặc đã `EndTurn`) | `Drop` |

**Vì sao có đuôi:** mic có độ trễ vài chục mili-giây và người dùng hay nhả phím trước khi dứt
âm cuối. **Vì sao có `Flush`:** dừng gửi đột ngột thì server giữ câu cuối lại chờ
thêm tiếng — và trả nó ra ở ĐẦU lượt nói sau, kể cả 3 phút sau. Spike (Task 0) đo: `audioStreamEnd`
được nhận nhưng không có tác dụng trên model `live-translate`; 1000 ms số 0 gửi đúng nhịp thì ra trọn
câu sau ~1,9s. Engine dùng `flush = 1000 ms` (hằng). Chunk `Flush` là số 0 THẬT — tiếng mic
đọc được trong pha này bị xoá, nên sau khi nhả phím không một byte tiếng thật nào được gửi.

Vòng gửi của engine khi `talkHeld` khác null:

```
pacer.MayProduce → Read (LUÔN đọc) → pacer.Produced
  → ptt.Next(talkHeld(), now):
       Drop    → bỏ chunk
       Flush   → xoá chunk về số 0 → gửi (BỎ QUA EnergyGate: nó chặn im lặng)
       EndTurn → bỏ chunk, ghi log
       Send    → EnergyGate → gửi
```

**Luôn đọc kể cả khi không giữ phím.** Không đọc thì buffer 10s của `CaptureSource` tích tiếng
cũ, và lần nhấn sau gửi đi câu lẩm bẩm của 8 giây trước thay vì câu đang nói.

`talkHeld` hiện thực bằng `GetAsyncKeyState(vk) & 0x8000` — một hàm tĩnh nhỏ trong
`Input/KeyState.cs`. Gọi được từ thread bất kỳ; không cần message loop.

### 4.3 `TranslationRun` — tách ra từ `TrayApp`

Toàn bộ vòng đời một lần chạy đang rải trong `TrayApp` (`_source/_sink/_log/_engine/_cancel/
_running`, `Start/Stop/Cleanup/Finished`) chuyển vào một lớp. `TrayApp` giữ hai instance:
`_listen` và `_speak`. Mọi chú thích về race đã sửa (dọn lần chạy tự chết trước khi bật lại,
so tham chiếu Task ở `Finished`, đọc `FailureReason` trước `Stop`) đi theo code, không viết lại.

`TranslationRun` nhận: tên chiều (cho log và thông điệp), `AppSettings` đã áp chiều, hàm mở
nguồn (`loopback` hay mic), `Func<bool>? talkHeld`, `tailMs`, callback trạng thái/cảnh báo.

Menu:

```
Bật dịch nghe
  Bắt từ ▸      (thiết bị PHÁT — loopback, như cũ)
  Phát ra ▸
Bật dịch nói (giữ F8)        ← mờ nếu Speak == null
  Mic ▸         (thiết bị THU)
  Phát vào ▸    (thiết bị PHÁT)
─────────
Kiểm tra thiết bị            (chỉ chiều nghe, như cũ)
Mở thư mục log
Tải lại cấu hình             (từ chối nếu một trong hai chiều đang chạy)
─────────
Thoát
```

Đổi thiết bị trong submenu bị từ chối khi **chiều đó** đang chạy; chiều kia không ảnh hưởng.

Tooltip (giới hạn 63 ký tự): `LiveTranslate — Nghe: <trạng thái> · Nói: <trạng thái>`, cắt
nếu dài. Lỗi đầy đủ vẫn đi qua hộp thoại như hiện nay.

## 5. Luồng chiều nói

1. Bấm "Bật dịch nói" → kiểm `ValidateBeforeStart` → tìm mic (`DataFlow.Capture`) và
   `CABLE-A Input` (`DataFlow.Render`) → không thấy thì báo, **không tự chọn thiết bị khác**.
2. Mở phiên với `targetLanguageCode = ja`, giữ ấm suốt lúc bật, tự xoay ở 510s như chiều 1.
3. Giữ phím → gửi; nhả → đuôi `tailMs` → 1s số 0 đúng nhịp → hết lượt.
4. Audio 24 kHz về → `TranslateStreamPlayer` → `CABLE-A Input` → app họp.
5. Transcript `GỐC`/`DỊCH` vào `…_noi.log`.

## 6. Xử lý lỗi

- Mọi đường lỗi của engine giữ nguyên cho cả hai chiều: hết quota, nối lại thất bại, thiết bị
  ngắt. Mỗi `TranslationRun` tự báo lỗi của nó; chiều kia chạy tiếp.
- **Chiều nói dừng = người dùng câm trong cuộc họp**: app họp chỉ nghe `CABLE-A Output`, giờ là
  im lặng. Không có bypass (1.2), nên hộp thoại lỗi của chiều nói phải nói thẳng:
  *"Dịch nói đã dừng: <lý do>. Bạn đang bị câm trong cuộc họp — đổi mic của app họp về mic thật."*
- Hết quota (1011) trên key dùng chung nhiều khả năng giết cả hai chiều gần như cùng lúc: hai
  hộp thoại. Chấp nhận, không gộp.
- Phím push-to-talk không cần đăng ký nên không có lỗi "phím bị app khác chiếm"; đổi lại, nó
  không bị nuốt (3).

## 7. Kiểm thử

### Task 0 — spike chạy thật, PHẢI ĐẠT trước khi viết code

Code spike là đồ bỏ, không vào repo. Ghi kết quả vào `2026-10-12-live-translate-speak-spike-run.txt`.

1. **`audioStreamEnd` trên model `live-translate`:** nói một câu, dừng gửi + gửi
   `audioStreamEnd`. Server trả trọn bản dịch câu cuối không, và trong bao lâu? So với: dừng
   gửi mà không gửi gì; dừng gửi rồi gửi 1s im lặng. Nếu `audioStreamEnd` bị từ chối (1007) hoặc
   không có tác dụng mà im lặng thì có → `EndTurn` đổi thành "gửi N ms số 0", sửa spec trước.
   **Kết quả:** không 1007 nhưng không tác dụng; 1s im lặng thì có → pha `Flush` (4.2).
2. **Hai phiên song song trên một key AI Studio:** mở hai phiên, giữ 2 phút. Nếu phiên thứ hai
   bị từ chối → thiết kế B không chạy được trên key này; dừng và báo người dùng.
   **Kết quả:** chạy được — hai phiên cùng dịch, sống qua 90s im lặng.

### Unit test (TDD)

- `PushToTalkGate`: mọi dòng bảng 4.2, `EndTurn` đúng một lần, giữ lại giữa đuôi thì tiếp tục
  `Send` không `EndTurn`, `tail = 0`.
- `SettingsLoader`: không có `speak` → `Speak == null`; có đủ; vắng trường → mặc định; vắng
  `capture.deviceMatch` → lỗi; phím sai tên / có modifier / `None` → lỗi; `tailMs` âm → lỗi.
- `SettingsValidator`: luật 3.1.4 chống vòng lặp chéo.
- `SpeakSettings.ApplyTo`: các trường chiều nói đè đúng, `ApiKey`/`Model`/`RotateAfterSeconds`
  giữ của chung, `Speak` của kết quả là null.
- `SettingsWriter.PatchDeviceMatch("speak.capture")`: tạo mục lồng khi chưa có, giữ khoá lạ và
  `apiKey`, không phân biệt hoa thường ở cả hai cấp.
- `PushToTalkGate` pha `Flush`: biên `tail`/`tail + flush`, giữ lại giữa flush thì tiếp tục lượt cũ, `tail = 0`.
- `TranscriptLog.FileNameFor` có hậu tố.
- Toàn bộ test chiều 1 hiện có phải xanh không sửa — bằng chứng chiều 1 không đổi.

### Checklist tay (sau khi cài VB-CABLE A+B)

1. File `settings.json` cũ, không có `speak`: chiều nghe chạy như trước, nút nói bị mờ.
2. Chiều nói một mình: giữ phím nói tiếng Việt, nghe tiếng Nhật trên `CABLE-A Output` (dùng
   "Listen to this device" của Windows hoặc app ghi âm). Nhả phím giữa câu → câu cuối vẫn ra.
3. Không giữ phím, nói to → không có gì ra `CABLE-A`, log không có dòng `GỐC`.
4. Hai chiều cùng lúc trong một cuộc họp thử: không vọng, không dịch ngược tiếng Nhật về tai.
5. Rút mic giữa chừng → chỉ chiều nói báo lỗi kèm câu "bạn đang bị câm"; chiều nghe chạy tiếp.
6. Giữ phím qua mốc xoay phiên 510s → không mất đoạn nào trong transcript.

## 8. Chi phí

Theo spec v1 §10.3: phiên chiều nói giữ ấm tải xuống ~172 MB/giờ kể cả khi không nói; bật cả
hai chiều ≈ 344 MB/giờ tải xuống. Gửi lên của chiều nói chỉ tốn theo thời gian giữ phím.

## 9. Rủi ro còn lại

1. **Câm khi chiều nói chết** — không bypass; giảm nhẹ bằng thông điệp ở 6. Trước buổi quan
   trọng phải biết cách đổi mic trong app họp.
2. **Phím không bị nuốt** — chọn sai phím là vừa nói vừa kích hoạt chức năng của app đang focus.
3. **1s số 0 đủ đẩy câu cuối** — mới đo một lần (spike); checklist tay kiểm lại với giọng thật.
4. **Độ trễ đổi lượt 1–2s** — bản chất của phiên dịch (spec v1 §10.4.2), không sửa bằng code.
