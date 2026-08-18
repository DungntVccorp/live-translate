# Thiết kế: Micro ảo đọc text (Virtual Mic TTS)

- **Ngày:** 2026-08-18
- **Trạng thái:** Đã duyệt thiết kế, chờ lập kế hoạch triển khai
- **Phạm vi triển khai:** Nội bộ (máy cá nhân / vài máy trong nhóm)

## 1. Bối cảnh và mục tiêu

Người dùng cần một "card sound ảo" trên Windows: bôi đen text ở bất kỳ đâu, sao chép, bấm một phím tắt toàn cục, và một tool lắng nghe bên ngoài (nhận đầu vào từ micro) sẽ nghe thấy giọng đọc của đoạn text đó.

Đồng thời, tool lắng nghe được kích hoạt bằng phím **Right Alt** theo cơ chế bật/tắt. Phần mềm này phải tự gửi phím đó ra ngoài: bật trước khi đọc, tắt sau khi đọc xong.

### Mục tiêu

1. Âm thanh TTS đi vào một thiết bị thu ảo, cách ly hoàn toàn với card sound thật.
2. Kích hoạt bằng một phím tắt toàn cục, đọc nội dung clipboard.
3. Tự động gửi Right Alt (toggle) bao quanh thời gian phát.
4. Không bao giờ để tool lắng nghe kẹt ở trạng thái đang-nghe.
5. Chạy offline, không cần mạng, không phát sinh chi phí.

### Ngoài phạm vi

- Viết driver âm thanh kernel-mode riêng (cần EV certificate + WHQL).
- Cửa sổ gõ text trực tiếp, soundboard câu mẫu, HTTP API.
- Giọng tiếng Việt (Windows không phát hành giọng vi-VN cho SAPI/OneCore).
- Cloud TTS, neural TTS chạy cục bộ.

## 2. Khảo sát môi trường hiện tại

Kết quả kiểm tra máy đích ngày 2026-08-18:

| Hạng mục | Trạng thái |
|---|---|
| Thiết bị âm thanh | Realtek HD Audio, AB13X USB Audio, Logi C270 webcam, AMD HD Audio |
| VB-CABLE | Chưa cài |
| .NET SDK | Chưa cài |
| Giọng SAPI5 (desktop) | 12 giọng, gồm `TTS_MS_EN-US_DAVID_11.0`, `TTS_MS_EN-US_ZIRA_11.0` |
| Giọng OneCore | 31 giọng, gồm David, Mark, Zira (en-US) |
| Giọng tiếng Việt | Không có ở cả hai kho |

Kết luận: ngôn ngữ đọc là **en-US**, dùng được giọng David/Zira của SAPI5 ngay, không cần cài thêm gói giọng nói.

## 3. Quyết định kiến trúc

### 3.1 Không viết driver, dùng VB-CABLE

Một audio endpoint thật trên Windows bắt buộc phải là driver kernel-mode (PortCls/AVStream, mẫu chính thức SysVAD). Phân phối driver đòi hỏi EV Code Signing Certificate và WHQL/Attestation signing qua Microsoft Partner Center.

Vì phạm vi là nội bộ, dự án dùng **VB-CABLE** — driver miễn phí, đã ký hợp lệ, tạo sẵn cặp thiết bị ảo:

- `CABLE Input` — thiết bị **phát** ảo, nơi phần mềm này đổ âm thanh vào.
- `CABLE Output` — thiết bị **thu** ảo, nơi tool lắng nghe chọn làm micro.

### 3.2 Không dùng loopback / Stereo Mix

Phương án thu ngược từ đường ra loa bị loại vì đường ra loa chở mọi âm thanh trong máy (nhạc, thông báo hệ thống, tiếng người khác trong cuộc họp). Tool lắng nghe sẽ nghe hết, và có nguy cơ tạo vòng lặp âm thanh.

Virtual cable là một đường riêng, cách ly: chỉ những gì phần mềm này đổ vào mới chảy qua.

### 3.3 Không đổi thiết bị phát mặc định của Windows

Phương án gọi `SetOutputToDefaultAudioDevice()` rồi đặt CABLE Input làm thiết bị mặc định bị loại vì nó chuyển hướng toàn bộ âm thanh hệ thống vào cable — người dùng không nghe được gì nữa.

### 3.4 SAPI5 (System.Speech) thay vì OneCore

Chọn `System.Speech.Synthesis` vì:

- Giọng David/Zira (en-US) đã có sẵn, đủ dùng.
- API đơn giản, xuất thẳng ra `Stream` WAV.
- Không phải target `net8.0-windows10.0.19041.0` để gọi WinRT.

Đánh đổi: không truy cập được giọng Mark của OneCore. Chấp nhận được. Lớp trừu tượng `ITtsEngine` giữ chỗ để thay engine sau này mà không phải sửa phần audio hay hotkey.

## 4. Kiến trúc tổng thể

```
Người dùng bôi đen text -> Ctrl+C -> bấm Ctrl+Alt+S
        |
        v
  HotkeyListener --> ClipboardReader --> SpeechQueue
                                              |
                    +-------------------------+----------------------+
                    v                         v                      v
             SapiTtsEngine             HotkeySender             AudioRouter
             (text -> WAV)             (SendInput RAlt)         (phát WAV)
                                                                     |
                                              +----------------------+----------+
                                              v                                 v
                                    WasapiOut -> CABLE Input          WasapiOut -> tai nghe
                                              |                        (monitor, tùy chọn)
                                              v
                                       CABLE Output
                                              |
                                              v
                                     Tool lắng nghe bên ngoài
```

Nhánh ra tai nghe là bản sao song song, chỉ để người dùng tự nghe. Đây là ngõ cụt: tool lắng nghe không đọc từ đó. Tắt nhánh này không ảnh hưởng chức năng chính.

## 5. Trình tự thực thi

`SpeechQueue` điều phối trình tự sau cho mỗi lần kích hoạt:

```
1. Đọc và chuẩn hóa text từ clipboard
   -> nếu rỗng: dừng tại đây, KHÔNG gửi Right Alt

2. Tìm thiết bị CABLE Input
   -> nếu không thấy: dừng tại đây, KHÔNG gửi Right Alt

3. Tổng hợp giọng -> WaveStream trong RAM        [tool vẫn đang TẮT]

4. try {
       HotkeySender.Press()                      [gửi Right Alt lần 1 -> tool BẬT]
       await Task.Delay(preDelayMs)
       await AudioRouter.PlayAsync(...)
       await Task.Delay(postDelayMs)
   } finally {
       HotkeySender.Press()                      [gửi Right Alt lần 2 -> tool TẮT]
   }
```

**Vì sao tổng hợp giọng ở bước 3, trước khi bật tool:** SAPI mất vài chục đến vài trăm mili giây để render tùy độ dài câu. Nếu bật tool trước rồi mới render, tool sẽ nghe một khoảng im lặng vô nghĩa. Render trước thì tool chỉ mở đúng bằng thời lượng câu nói.

**Vì sao bước 1 và 2 nằm ngoài `try`:** nếu chưa có gì để đọc hoặc không có thiết bị để phát, việc gửi Right Alt chỉ làm tool bật rồi tắt vô ích.

## 6. Các thành phần

Mỗi thành phần một file, một nhiệm vụ, kiểm thử được độc lập.

### 6.1 `HotkeyListener`

Đăng ký phím tắt toàn cục qua `RegisterHotKey` trên một message-only window, xử lý `WM_HOTKEY`, bắn sự kiện `Triggered`.

```csharp
public interface IHotkeyListener : IDisposable
{
    event EventHandler Triggered;
    bool Register(HotkeyCombo combo);   // false nếu phím đã bị app khác chiếm
    void Unregister();
}
```

### 6.2 `ClipboardReader`

Đọc text từ clipboard trên STA thread (bắt buộc với Clipboard API của WinForms).

Chuẩn hóa:

- Loại bỏ ký tự điều khiển (trừ xuống dòng và tab).
- Gộp khoảng trắng liên tiếp thành một.
- Giữ nguyên ký tự xuống dòng — SAPI tự ngắt nghỉ tự nhiên.
- Trim hai đầu.
- Nếu dài hơn `text.maxChars`, cắt tại ranh giới câu gần nhất trước giới hạn (dấu chấm, chấm than, chấm hỏi, xuống dòng); nếu không tìm được ranh giới câu thì cắt tại ranh giới từ gần nhất.

```csharp
public interface IClipboardReader
{
    string? ReadNormalizedText(int maxChars, out bool wasTruncated);
}
```

### 6.3 `ITtsEngine` / `SapiTtsEngine`

```csharp
public interface ITtsEngine : IDisposable
{
    Task<WaveStream> SynthesizeAsync(string text, CancellationToken ct);
    IReadOnlyList<string> GetVoiceNames();
    void SelectVoice(string voiceName);   // fallback nếu không tìm thấy
    void SetRate(int rate);               // -10..+10
    void SetVolume(int volume);           // 0..100
}
```

`SapiTtsEngine` dùng `SpeechSynthesizer.SetOutputToWaveStream(MemoryStream)` rồi `Speak(text)`, trả về `WaveFileReader` bọc quanh stream đó.

Nếu `voiceName` trong cấu hình không tồn tại, chọn giọng en-US đầu tiên có sẵn và ghi cảnh báo vào log.

### 6.4 `AudioRouter` và `IAudioDeviceCatalog`

```csharp
public interface IAudioDeviceCatalog
{
    IAudioOutputDevice? FindByNameContains(string match);   // không phân biệt hoa thường
    IAudioOutputDevice? GetDefaultOutput();
}

public interface IAudioRouter
{
    Task PlayAsync(WaveStream wave,
                   IAudioOutputDevice primary,
                   IAudioOutputDevice? monitor,
                   float monitorVolume,
                   CancellationToken ct);
    void Stop();
}
```

**Tìm thiết bị theo tên, không theo chỉ số.** Chỉ số thiết bị thay đổi mỗi khi cắm/rút USB. Khớp chuỗi con không phân biệt hoa thường trên `MMDevice.FriendlyName` để chịu được tên đầy đủ `CABLE Input (VB-Audio Virtual Cable)`.

**Bắt buộc resample.** SAPI xuất 16 kHz mono, còn CABLE Input mặc định chạy 44.1 kHz stereo. `AudioRouter` phải đọc `AudioClient.MixFormat` của thiết bị đích và chuyển đổi bằng `MediaFoundationResampler` trước khi khởi tạo `WasapiOut` ở chế độ shared — nếu không, `Init()` sẽ ném lỗi định dạng không được hỗ trợ.

**Phát song song hai thiết bị.** Khi bật monitor, `WaveStream` được đọc một lần vào bộ đệm rồi tạo hai `WasapiOut` độc lập, mỗi cái có resampler riêng vì hai thiết bị có thể khác mix format. Hai luồng chạy đồng thời; `PlayAsync` hoàn thành khi thiết bị chính phát xong. Lỗi ở nhánh monitor được nuốt và ghi log — không được làm hỏng nhánh chính.

### 6.5 `HotkeySender` và `ISendInputGateway`

```csharp
public interface ISendInputGateway
{
    uint Send(INPUT[] inputs);   // trả về số sự kiện được chấp nhận
}

public interface IHotkeySender
{
    void Press(KeyCombo combo);   // một lần nhấn-nhả trọn vẹn
}
```

**Right Alt phải gửi đúng phím bên phải.** Windows phân biệt `VK_LMENU` (0xA4) và `VK_RMENU` (0xA5). Gửi Alt chung chung sẽ được hiểu là Alt trái. `HotkeySender` bơm:

```
scancode = 0x38
flags    = KEYEVENTF_SCANCODE | KEYEVENTF_EXTENDEDKEY
```

Cờ `KEYEVENTF_EXTENDEDKEY` chính là thứ phân biệt Alt phải với Alt trái ở tầng scancode. Một lần `Press()` gửi cặp down + up. Chế độ toggle gọi `Press()` hai lần: một lần trước khi phát, một lần sau khi phát.

**Khi `remoteHotkey.enabled` là `false`.** `SpeechQueue` bỏ qua cả hai lần `Press()` và chỉ tổng hợp rồi phát âm thanh vào `CABLE Input`. Dùng khi người dùng muốn tự bấm Right Alt bằng tay, hoặc khi tool đích đang ở chế độ nghe liên tục. BB-1 không áp dụng trong trường hợp này vì app chưa từng bật tool.

**Phát hiện UIPI.** Nếu tiến trình đích chạy với quyền cao hơn, `SendInput` trả về số sự kiện nhỏ hơn số gửi đi. `HotkeySender` so sánh giá trị trả về và bắn sự kiện cảnh báo để `TrayApp` nhắc người dùng chạy bằng quyền Administrator.

**Cảnh báo AltGr.** Trên các bố cục bàn phím không phải US, Windows biến Right Alt thành AltGr và tự sinh kèm Ctrl trái. Lúc khởi động, app kiểm tra bố cục bàn phím hiện hành qua `GetKeyboardLayout` và hiện cảnh báo nếu bố cục đó có AltGr, vì tool đích có thể nhận thành `Ctrl+Alt` thay vì `Alt` đơn thuần.

### 6.6 `SpeechQueue`

Nơi chứa toàn bộ logic trình tự ở mục 5. Đây là thành phần quan trọng nhất và là trọng tâm của bộ test.

```csharp
public sealed class SpeechQueue
{
    Task TriggerAsync();   // gọi mỗi khi hotkey được bấm
}
```

Trạng thái: `Idle` hoặc `Speaking`. Khi đang `Speaking` mà `TriggerAsync()` được gọi lần nữa, đó là **phanh khẩn cấp**: hủy `CancellationToken` đang chạy, dừng `AudioRouter`, và để khối `finally` gửi Right Alt lần 2. Không xếp câu mới vào hàng đợi.

Lý do chọn hủy thay vì xếp hàng: lúc đó tool lắng nghe đang bật, khả năng người dùng muốn dừng gấp cao hơn khả năng muốn đọc thêm.

### 6.7 `AppSettings`

Đọc/ghi `settings.json` đặt cạnh file `.exe`. Có `Reload()` để tray menu nạp lại cấu hình mà không cần khởi động lại app.

Kiểm tra hợp lệ lúc nạp:

- `triggerHotkey` phải khác `remoteHotkey.keys` — nếu trùng, `SendInput` sẽ tự kích hoạt lại chính app này, tạo vòng lặp. Từ chối nạp và báo lỗi.
- `rate` trong khoảng -10..10, `volume` 0..100, `monitor.volume` 0.0..1.0, các giá trị delay lớn hơn hoặc bằng 0, `maxChars` lớn hơn 0. Giá trị ngoài khoảng bị kẹp về biên gần nhất.

### 6.8 `TrayApp`

`NotifyIcon` ở khay hệ thống, không có cửa sổ chính.

```
● Sẵn sàng                    <- "▶ Đang đọc…" khi tool đang bật
-------------------------
Giọng          >  ( ) David   (•) Zira
Tốc độ         >  -5 … 0 … +5
-------------------------
[x] Nghe lại qua tai nghe
[x] Gửi phím tắt ra ngoài
-------------------------
Mở settings.json
Tải lại cấu hình
Thoát
```

Icon đổi màu khi đang đọc. Đây không phải trang trí: lúc đó tool lắng nghe đang bật, người dùng cần tín hiệu nhìn thấy được ngay để biết khi nào nó đóng lại.

Mục "Gửi phím tắt ra ngoài" cho phép tắt nhanh tính năng SendInput khi không dùng tool lắng nghe, không cần sửa file cấu hình.

## 7. Cấu hình

`settings.json`:

```json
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
```

| Khóa | Ý nghĩa |
|---|---|
| `triggerHotkey` | Phím tắt toàn cục để kích hoạt đọc |
| `output.deviceMatch` | Chuỗi con khớp tên thiết bị phát đích |
| `output.monitor.deviceMatch` | Rỗng = dùng thiết bị phát mặc định của Windows |
| `output.monitor.volume` | 0.0–1.0, chỉ ảnh hưởng nhánh nghe lại |
| `tts.rate` | Thang SAPI -10..+10, 0 là tốc độ thường |
| `remoteHotkey.keys` | Phím gửi ra ngoài; `RAlt` = Alt phải |
| `remoteHotkey.mode` | `toggle` — nhấn bật, nhấn lại tắt |
| `remoteHotkey.preDelayMs` | Chờ sau khi bật tool, trước khi phát |
| `remoteHotkey.postDelayMs` | Chờ sau khi phát xong, trước khi tắt tool |
| `text.maxChars` | Giới hạn độ dài, vượt thì cắt tại ranh giới câu |

`preDelayMs` và `postDelayMs` là hai giá trị cần tinh chỉnh thực tế theo tool đích.

## 8. Bất biến an toàn

Đây là các điều kiện không được phép vi phạm trong bất kỳ nhánh thực thi nào.

**BB-1: Tool lắng nghe không bao giờ được kẹt ở trạng thái bật.**
Mọi đường thoát khỏi vùng "đã gửi Right Alt lần 1" phải gửi Right Alt lần 2 — kể cả khi có exception, khi bị hủy, hay khi tiến trình thoát. Thực hiện bằng khối `finally` cộng với hook `AppDomain.CurrentDomain.ProcessExit`.

**BB-2: Không bao giờ tự động phát ra loa mặc định khi thiếu thiết bị đích.**
Nếu không tìm thấy `CABLE Input`, app im lặng và báo lỗi. Phát ra loa trong lúc người dùng đang họp sẽ khiến micro thật thu lại và cả phòng nghe thấy theo cách không lường trước. Thà không phát gì còn hơn.

**BB-3: Không gửi Right Alt khi không có gì để phát.**
Clipboard rỗng, hoặc thiếu thiết bị đích, thì không được bật tool lên rồi tắt vô ích.

**BB-4: Hotkey vào và hotkey ra không được trùng nhau.**
Kiểm tra lúc nạp cấu hình, từ chối khởi động nếu vi phạm.

## 9. Xử lý lỗi

| Lỗi | Hành vi |
|---|---|
| Clipboard rỗng hoặc không phải text | Bỏ qua, balloon nhắc. Không gửi Right Alt (BB-3) |
| Text dài hơn `maxChars` | Cắt tại ranh giới câu, balloon báo đã cắt, vẫn đọc phần đã cắt |
| Không tìm thấy `CABLE Input` | Icon cảnh báo, balloon báo. Không đọc, không gửi Right Alt (BB-2, BB-3) |
| Không tìm thấy giọng đã cấu hình | Dùng giọng en-US đầu tiên có sẵn, ghi log cảnh báo |
| Không có giọng en-US nào | Icon cảnh báo, balloon báo, không đọc |
| SAPI ném lỗi khi tổng hợp | Bỏ qua lần đọc đó. Right Alt chưa từng được gửi nên không cần dọn dẹp |
| Lỗi khi đang phát | Dừng phát, vẫn gửi Right Alt lần 2 (BB-1) |
| Bấm hotkey lần 2 khi đang đọc | Hủy ngay, dừng phát, gửi Right Alt lần 2 |
| `SendInput` bị UIPI chặn | Phát hiện qua giá trị trả về, balloon nhắc chạy bằng quyền Administrator |
| Thiết bị monitor không tồn tại | Bỏ qua nhánh monitor, vẫn phát nhánh chính bình thường |
| `settings.json` sai cú pháp | Dùng cấu hình mặc định, balloon báo lỗi, không crash |
| `settings.json` không tồn tại | Tạo file với giá trị mặc định |
| `RegisterHotKey` thất bại | Balloon báo rõ tổ hợp phím nào đang bị chiếm |
| Bố cục bàn phím có AltGr | Balloon cảnh báo Right Alt có thể bị hiểu thành Ctrl+Alt |
| App thoát đột ngột khi tool đang bật | Hook `ProcessExit` gửi Right Alt lần cuối (BB-1) |

## 10. Chiến lược kiểm thử

Phát triển theo TDD. `ISendInputGateway` và `IAudioDeviceCatalog` được tách thành interface để `SpeechQueue` — nơi chứa toàn bộ logic trình tự — kiểm thử được hoàn toàn mà không cần loa, không cần VB-CABLE, không phát ra tiếng.

### Test tự động

**`SpeechQueue` (quan trọng nhất):**

1. Trình tự đúng: synthesize, press, chờ preDelay, play, chờ postDelay, press.
2. Engine ném exception, **không gọi press lần nào** — vì press chưa từng xảy ra ở thời điểm đó (BB-3).
3. `AudioRouter` ném exception, **vẫn gọi press đúng 2 lần**. Đây là test đáng giá nhất trong toàn bộ dự án; nó bảo vệ BB-1.
4. Hủy giữa chừng, gọi `Stop()` trước rồi press lần thứ 2.
5. Clipboard rỗng, không gọi press lần nào (BB-3).
6. Không tìm thấy thiết bị đích, không phát, không press (BB-2, BB-3).
7. Kích hoạt lần 2 khi đang `Speaking`, hủy phiên hiện tại, không tạo phiên mới.
8. Tôn trọng `preDelayMs` và `postDelayMs` đúng thứ tự (dùng đồng hồ ảo).
9. `remoteHotkey.enabled` là `false`, vẫn phát âm thanh nhưng không press lần nào.

**`HotkeySender`:**

9. Sinh đúng trường cho Right Alt: scancode `0x38`, cờ `KEYEVENTF_SCANCODE | KEYEVENTF_EXTENDEDKEY`, đủ cặp down/up.
10. Giá trị trả về của `SendInput` nhỏ hơn số sự kiện gửi, bắn sự kiện cảnh báo UIPI.

**`ClipboardReader`:**

11. Loại bỏ ký tự điều khiển, gộp khoảng trắng, giữ xuống dòng.
12. Cắt tại ranh giới câu khi vượt `maxChars`; lùi về ranh giới từ nếu không có ranh giới câu.
13. Clipboard rỗng hoặc chứa dữ liệu không phải text, trả về `null`.

**`AppSettings`:**

14. Từ chối cấu hình `triggerHotkey` trùng `remoteHotkey.keys` (BB-4).
15. Kẹp giá trị ngoài khoảng về biên gần nhất.
16. JSON hỏng, trả về cấu hình mặc định kèm thông báo lỗi, không ném exception.

**`AudioRouter`:**

17. Chọn đúng thiết bị theo khớp chuỗi con không phân biệt hoa thường.
18. Không tìm thấy thiết bị, trả về `null`, không ném exception.

### Kiểm tra thủ công

Việc thực sự phát ra tiếng không tự động hóa được và cũng không đáng. Checklist:

- Cài VB-CABLE, xác nhận `CABLE Input` và `CABLE Output` xuất hiện trong Sound Control Panel.
- Mở tool lắng nghe, chọn micro là `CABLE Output`.
- Sao chép một câu tiếng Anh, bấm `Ctrl+Alt+S`, xác nhận tool nhận được đúng nội dung.
- Xác nhận tool tự tắt sau khi đọc xong.
- Bấm `Ctrl+Alt+S` lần nữa giữa lúc đang đọc, xác nhận dừng ngay và tool tắt.
- Tắt monitor, xác nhận tool vẫn hoạt động y hệt.
- Rút thiết bị USB rồi cắm lại, xác nhận app vẫn tìm đúng `CABLE Input`.
- Tắt VB-CABLE trong Device Manager, xác nhận app báo lỗi và không phát ra loa (BB-2).
- Kill tiến trình app giữa lúc đang đọc, xác nhận tool được tắt (BB-1).

## 11. Môi trường và build

### Cần cài thủ công

| Thành phần | Cách cài |
|---|---|
| VB-CABLE | Tải từ `vb-audio.com/Cable`, giải nén, chạy `VBCABLE_Setup_x64.exe` bằng quyền Administrator, khởi động lại máy. Miễn phí (donationware) |
| .NET SDK 8 | `winget install Microsoft.DotNet.SDK.8` |

### Gói NuGet

- `NAudio` — liệt kê thiết bị WASAPI, resample, phát âm thanh.
- `System.Speech` — SAPI5; .NET Core không có sẵn nên phải thêm gói.

### Cấu hình project

- Target: `net8.0-windows`
- `UseWindowsForms=true` (cần cho `NotifyIcon` và Clipboard API)
- Xuất bản: `PublishSingleFile=true`, self-contained — ra một file `.exe` chạy độc lập, máy khác không cần cài .NET.

## 12. Cấu trúc thư mục

```
D:\example\
├─ VirtualMicTts.sln
├─ src\VirtualMicTts\
│  ├─ VirtualMicTts.csproj
│  ├─ Program.cs
│  ├─ TrayApp.cs
│  ├─ Core\
│  │  └─ SpeechQueue.cs
│  ├─ Input\
│  │  ├─ HotkeyListener.cs
│  │  ├─ ClipboardReader.cs
│  │  ├─ HotkeySender.cs
│  │  └─ ISendInputGateway.cs
│  ├─ Tts\
│  │  ├─ ITtsEngine.cs
│  │  └─ SapiTtsEngine.cs
│  ├─ Audio\
│  │  ├─ AudioRouter.cs
│  │  └─ IAudioDeviceCatalog.cs
│  ├─ Config\
│  │  └─ AppSettings.cs
│  └─ settings.json
└─ tests\VirtualMicTts.Tests\
   ├─ VirtualMicTts.Tests.csproj
   ├─ SpeechQueueTests.cs
   ├─ HotkeySenderTests.cs
   ├─ ClipboardReaderTests.cs
   ├─ AppSettingsTests.cs
   └─ AudioRouterTests.cs
```

## 13. Tiêu chí hoàn thành

1. Toàn bộ test tự động ở mục 10 chạy xanh.
2. Checklist thủ công ở mục 10 hoàn tất trên máy đích.
3. Bốn bất biến an toàn ở mục 8 đều có test bảo vệ.
4. `dotnet publish` ra một file `.exe` chạy được, không cần cài .NET.
5. `settings.json` mặc định hoạt động ngay sau khi cài VB-CABLE, không phải sửa gì.
