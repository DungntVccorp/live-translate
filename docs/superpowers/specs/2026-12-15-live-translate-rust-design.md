# Thiết kế: port LiveTranslate sang Rust, giao diện iced

Ngày: 2026-12-15. Thay thế phần cài đặt của `src/LiveTranslate` (C#). Hành vi lấy theo hai spec
cũ — `2026-09-11-live-translate-design.md` (chiều nghe) và `2026-10-12-live-translate-speak-design.md`
(chiều nói) — cộng với các comment trong code C#, vốn ghi lại những bài học trả giá bằng lỗi server thật.

## 1. Ý định

Viết lại LiveTranslate bằng Rust, cả lõi lẫn giao diện. Menu khay WinForms được thay bằng một cửa sổ
iced tử tế. Icon khay để làm sau. VirtualMicTts vẫn giữ nguyên C#.

### Mục tiêu

- Bản Rust làm được mọi việc bản C# đang làm, với **cùng hành vi** ở lõi: giao thức, nhịp gửi, cổng
  im lặng, push-to-talk, xoay phiên, nối lại, xử lý lỗi thiết bị, log transcript.
- Cửa sổ iced theo bố cục A "Bảng điều khiển" (mục 6) thay cho menu khay.
- `settings.json` hiện tại dùng lại được nguyên văn: cùng tên khoá, cùng mặc định, cùng luật kiểm.
- Ra một file `.exe` duy nhất, không cần cài .NET runtime.

### Không làm

- Icon khay hệ thống: để đợt sau. Đợt này đóng cửa sổ là thoát app.
- Port VirtualMicTts.
- Chạy được trên macOS hay Linux. Loopback và VB-CABLE chỉ có trên Windows.
- Tính năng mới ngoài giao diện: không đồng hồ mức tiếng, không đổi model, không thêm ngôn ngữ.

### Coi là thất bại dù vẫn "chạy được"

- "Sửa cho đúng tài liệu" một chỗ mà code C# cố ý làm trái tài liệu (xem mục 4). Mỗi chỗ đó đã từng
  làm hỏng phiên thật.
- Gửi audio nhanh hơn thời gian thực, dẫn tới `1011 Resource exhausted`.
- Tự chọn thiết bị khác khi không tìm thấy thiết bị đã cấu hình.
- `apiKey` lọt ra log, ra giao diện (trừ ô nhập có che ký tự) hoặc ra thông điệp lỗi.
- Lỗi làm dừng dịch mà người dùng không thấy ngay (họ đang nghe, không nhìn màn hình).

## 2. Ràng buộc

- Windows 10/11 x64. Âm thanh dùng WASAPI chế độ shared.
- Gemini Live API qua WebSocket. Model mặc định `models/gemini-3.5-live-translate-preview`, ghi trong
  `settings.json` (khoá `model`).
- Hai chiều chạy độc lập với nhau, mỗi chiều có phiên WebSocket riêng trên cùng một API key. Spike
  ngày 2026-10-12 đã xác nhận hai phiên song song chạy được.
- Bản C# `src/LiveTranslate` **giữ nguyên** cho tới khi bản Rust qua đủ checklist tay ở mục 9. Sau đó
  mới xoá nó cùng `tests/LiveTranslate.Tests`, và sửa README cùng `VirtualMicTts.sln`. Việc xoá là một
  bước riêng, có người dùng xác nhận.

## 3. Các cách đã cân nhắc

1. **Workspace hai crate: `lt-core` + `lt-app`, âm thanh dùng crate `wasapi`.** ← **đã chọn**
   Lõi không dính UI nên test và chạy thật được mà không cần cửa sổ. `wasapi` có cùng mô hình với
   NAudio: liệt kê endpoint theo friendly name, loopback trên endpoint phát, báo lỗi
   `AUDCLNT_E_DEVICE_INVALIDATED`. Nhờ vậy các bài học trong comment C# chuyển sang gần như nguyên
   vẹn. Đổi lại phải tự viết lớp vỏ âm thanh mỏng cho Windows. Chấp nhận được vì app vốn chỉ chạy
   trên Windows.
2. **Như cách 1 nhưng dùng `cpal`.** API gọn và chạy được nhiều nền tảng, nhưng lợi thế đó vô nghĩa
   vì loopback và VB-CABLE chỉ có trên Windows. `cpal` cũng ít quyền kiểm soát endpoint và báo lỗi
   thiết bị kém rõ ràng hơn. Loại.
3. **Một crate duy nhất, port từng file theo cấu trúc C#.** Bắt đầu nhanh hơn chút, nhưng không chạy
   được lõi khi chưa có cửa sổ, mà dây nối trong `TranslateEngine` chỉ kiểm được bằng chạy thật. Loại.

Người dùng chọn cách 1.

## 4. Giao thức: những chỗ phải giữ đúng

Toàn bộ kiến thức về giao thức nằm trong **một module** (`protocol`), tương đương `LiveMessages.cs`.
Code C# là nguồn chuẩn; dưới đây là những chỗ không được sửa "cho đúng tài liệu":

1. **URL:** `wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent?key=<url-escaped key>`.
   Luôn dùng `?key=`, không đoán dạng key theo tiền tố. Key dạng `AQ.A…` mà đưa vào `?access_token=`
   thì server trả 1008.
2. **Setup:** `inputAudioTranscription: {}` và `outputAudioTranscription: {}` nằm **ở cấp `setup`**,
   KHÔNG nằm trong `generationConfig`. Đặt sai chỗ thì server trả 1007. `generationConfig` gồm
   `responseModalities: ["AUDIO"]` và `translationConfig { targetLanguageCode, echoTargetLanguage }`.
   Chỉ gắn `sessionResumption: { handle }` khi thực sự có handle.
3. **Audio gửi lên:** `{"realtimeInput":{"audio":{"data":<base64 chuẩn>,"mimeType":"audio/pcm;rate=16000"}}}`.
   PCM 16-bit mono little-endian 16 kHz, mỗi chunk 3200 byte (100 ms). Base64 không được escape `+`
   (`serde_json` vốn không escape `+`, chỉ cần một test giữ điều này).
4. **Đọc frame từ server:** `setupComplete`, `goAway.timeLeft` (có `goAway` mà thiếu `timeLeft` thì vẫn
   tính là có goAway), `sessionResumptionUpdate.newHandle` (bỏ qua chuỗi rỗng), và trong
   `serverContent`: `inputTranscription.{text,languageCode}`, `outputTranscription.text`,
   `modelTurn.parts[].inlineData.data` (nối các part **đúng thứ tự**). Audio trả về là PCM 16-bit
   mono **24 kHz**.
5. **Frame JSON hỏng:** bỏ qua và ghi log, không giết phiên.
6. **Đóng phiên:** gửi frame Close rồi **không chờ** peer trả lời. Vòng nhận tự kết thúc khi thấy Close.
   Sau đó chờ vòng nhận tối đa 2 giây. Hết hạn hoặc lỗi thì bỏ nó lại và đi tiếp, không giết buổi họp.
   Chờ peer trong khi vòng nhận đang chờ mình là khoá chéo (spike đã treo 4 phút vì lỗi này).
7. **Đọc close frame:** lý do đóng (mã + mô tả) phải được ghi log. Lỗi xác thực và lỗi hình dạng setup
   đều chỉ hiện ra dưới dạng close frame.

## 5. Lõi (`lt-core`)

### 5.1 Thuần logic: port 1:1, kèm test

Mỗi lớp dưới đây là một module nhỏ. Hành vi và hằng số **y hệt** bản C#; tên đổi sang kiểu Rust.
Thời điểm luôn do người gọi truyền vào (`Duration` tính từ lúc bắt đầu), không module nào tự đọc đồng hồ.

| Module | Tương đương C# | Điểm phải giữ |
|---|---|---|
| `energy_gate` | `EnergyGate` | Đỉnh `> threshold` (không phải `>=`), giữ cổng mở thêm `hangover`; chưa có tiếng nào thì đóng |
| `push_to_talk` | `PushToTalkGate` | 4 quyết định Drop/Send/Flush/EndTurn; giữ phím lại giữa đuôi hoặc giữa flush là cùng lượt; EndTurn đúng một lần |
| `reconnect` | `ReconnectPolicy` | Tối đa 5 lần hỏng **liên tiếp**; `1011` hoặc `exhausted` (không phân biệt hoa thường) là lỗi chí mạng; chỉ `reset()` khi nhận `setupComplete` |
| `session_clock` | `SessionClock` | Xoay khi `now - opened >= rotateAfter` hoặc khi đã thấy goAway; `opened()` xoá cờ goAway |
| `wire_pacer` | `WirePacer` | 32000 byte/s theo đồng hồ thực; bù tối đa 2 giây |
| `protocol` | `LiveMessages` | Mục 4 |
| `settings` | `AppSettings`, `SpeakSettings`, `SettingsLoader`, `SettingsValidator`, `SettingsWriter` | Mục 7 |
| `transcript_log` | `TranscriptLog` | Tên file `yyyy-MM-dd_HHmmss[_nghe\|_noi].log`, UTF-8 có BOM, flush mỗi dòng, ghi được từ nhiều thread |
| `backoff` | `TranslateEngine.Backoff` | `1 << clamp(failures-1, 0, 4)` giây |

Toàn bộ 15 file test xUnit trong `tests/LiveTranslate.Tests` được port sang `cargo test`, từng ca một.
Test nào chỉ kiểm chi tiết riêng của .NET (ví dụ tên enum `Keys`) thì đổi sang kiểm hành vi tương đương.

### 5.2 Âm thanh: chạm phần cứng, mỏng, không unit-test

- **Liệt kê và tìm thiết bị.** Dùng friendly name, chỉ lấy endpoint Active, theo hướng Render (phát)
  hoặc Capture (thu). Khớp `deviceMatch` theo **chuỗi con, không phân biệt hoa thường, lấy thiết bị
  đầu tiên** (giống `DeviceMatcher`). Không tìm thấy thì trả lỗi kèm danh sách thiết bị đang có, và
  KHÔNG tự chọn thiết bị khác. Hàm khớp tên là logic thuần, có test.
- **`CaptureSource`.** Chiều nghe bắt loopback trên một endpoint **phát**; chiều nói thu từ một
  endpoint **thu**. Âm thanh đi qua bộ đệm vòng 10 giây (tràn thì bỏ mẫu cũ), downmix về mono, đổi
  tần số mẫu về 16 kHz bằng `rubato`, rồi ra i16. Có:
  - `read(&mut [u8]) -> usize`: trả 0 nghĩa là "chưa có", không phải "hết luồng".
  - `discard_backlog()`: bỏ mọi tiếng đã thu mà chưa đọc.
  - `fault() -> Option<Error>`: báo thiết bị đã chết, ví dụ `AUDCLNT_E_DEVICE_INVALIDATED`.
  - `device_name()`.

  Thread thu chạy riêng; lỗi thiết bị phải lộ ra qua `fault()`, không được im lặng.
- **`StreamPlayer`.** Một luồng phát sống suốt buổi trên endpoint phát. Đầu vào là PCM 24 kHz mono,
  đi qua bộ đệm 30 giây (tràn thì bỏ mẫu cũ), được đổi sang mix format của thiết bị (thường là 48 kHz
  stereo float) bằng `rubato`. **Hết dữ liệu thì phát im lặng, không được kết thúc luồng**: khoảng hở
  0,83 giây lúc xoay phiên không được làm mất tiếng cả buổi. Có `write(&[u8])`, `fault()`,
  `device_name()`.
- **`probe`.** Đo loopback trên một endpoint phát trong N giây, trả về tên thiết bị, định dạng, số byte
  và biên độ đỉnh (chỉ đọc đỉnh khi mix format là float32), giống `DeviceProbe`.

**Độ trễ resampler.** Bản C# cộng 1000 ms (`ResamplerLag`) vào đuôi push-to-talk để bù trễ của
MediaFoundation. Với `rubato`, độ trễ chỉ còn cỡ một khối xử lý, nên hằng này được đặt lại theo số đo
thật. Giữ nó là **một hằng có tên, kèm comment ghi số đo**, để chỉnh được khi checklist tay bước 2
(nhả phím giữa câu mà câu cuối vẫn ra) cho thấy lệch.

**Phím push-to-talk.** Đọc bằng `GetAsyncKeyState`, lấy bit cao (crate `windows`). Phím không bị nuốt.

### 5.3 Engine: dây nối

`TranslateEngine` và `TranslationRun` được port giữ đúng thứ tự quyết định:

1. Khởi động nguồn và đích **bên trong** khối có dọn dẹp: đích khởi động lỗi thì nguồn vẫn được dừng.
2. Vòng phiên lặp tới khi bị huỷ:
   - Mở phiên. Lỗi thì hỏi `reconnect`; lỗi chí mạng hoặc hết lượt thì gọi Fail, còn không thì backoff
     rồi thử lại.
   - Chạy vòng gửi và vòng nhận song song.
   - Đóng phiên (mục 4.6), chờ vòng nhận tối đa 2 giây.
   - Sau đó, **theo đúng thứ tự**: thiết bị chết thì Fail; lý do đóng là chí mạng thì Fail "hết quota";
     tới hạn xoay thì mở phiên mới; không còn được thử lại thì Fail; còn lại thì backoff rồi nối lại.
3. **Vòng gửi** dừng khi: bị huỷ, phiên không còn mở, tới hạn xoay, thiết bị chết, hoặc **vòng nhận đã
   kết thúc**. Mỗi lượt lặp:
   - Hỏi pacer. Chưa được phép thì ngủ 10 ms.
   - Đọc chunk. Đọc được 0 byte thì ngủ 10 ms.
   - Báo pacer số byte vừa sản xuất, kể cả khi chunk đó không được gửi đi.
   - Chiều nói hỏi phím **sau khi đã đọc**:
     - Drop: bỏ chunk và xả tồn đọng.
     - EndTurn: bỏ chunk, xả tồn đọng, ghi log "nhả phím — hết lượt".
     - Flush: xoá chunk thành toàn số 0 và gửi, bỏ qua cổng im lặng.
     - Send: đi tiếp xuống cổng im lặng.
   - Qua cổng im lặng thì gửi. Gửi lỗi thì thoát vòng.
4. **Vòng nhận:**
   - `setupComplete`: gọi `reconnect.reset()` và ghi log "phiên sẵn sàng".
   - goAway: đánh dấu clock để xoay phiên.
   - Có handle mới: lưu lại cho lần mở phiên sau.
   - Có audio: ghi vào player.
   - Có transcript: ghi log và phát sự kiện ra UI.
5. Push-to-talk gate tạo **một lần** ngoài vòng phiên, để giữ phím qua mốc xoay phiên vẫn là cùng
   một lượt nói. Đuôi = `tailMs + độ trễ resampler`, flush = 1000 ms.
6. Mỗi dòng log có dạng `[{giây,8:.1}s] {nội dung}`, giống bản C#.

Engine nói chuyện với ngoài qua channel, không gọi thẳng UI:

- Lệnh vào: `Start(settings đã áp chiều)` và `Stop`. Stop chờ có giới hạn 5 giây rồi dọn.
- Sự kiện ra:
  - `Status(String)`;
  - `Transcript { chiều, gốc/dịch, mã ngôn ngữ, text }`;
  - `Ended { lý do: Option<String> }`: `None` nghĩa là người dùng tự tắt, `Some` nghĩa là engine tự
    chết hoặc task panic.

Runtime bất đồng bộ là `tokio`; WebSocket dùng `tokio-tungstenite` với TLS. Hai chiều là hai
`TranslationRun` độc lập. Một chiều chết không kéo chiều kia theo.

Có thêm một binary console phục vụ phát triển, **không ship**, để chạy thật lõi trước khi có UI:
`lt-cli listen` và `lt-cli speak` đọc `settings.json` và in log ra stdout.

## 6. Giao diện (`lt-app`, iced)

Bố cục A "Bảng điều khiển", người dùng đã chọn qua mockup:

```
┌ LiveTranslate ─────────────────────────────── ⚙ Cài đặt ┐
│ ┌ 🎧 Dịch nghe → vi ───[Tắt]┐ ┌ 🎤 Dịch nói → ja ──[Bật]┐ │
│ │ ● Đang dịch · phiên 3:12   │ │ ○ Đã tắt · giữ F8 để nói │ │
│ │ Bắt từ  [CABLE Input ▾]    │ │ Mic      [Microphone ▾]  │ │
│ │ Phát ra [Headphones ▾]     │ │ Phát vào [Hi-Fi Cable ▾] │ │
│ └────────────────────────────┘ └──────────────────────────┘ │
│ ▸ Transcript                                                │
│ [Kiểm tra thiết bị]  [Mở thư mục log]                       │
└─────────────────────────────────────────────────────────────┘
```

- **Thẻ Nghe và thẻ Nói.** Mỗi thẻ có:
  - nút Bật/Tắt;
  - dòng trạng thái, có chấm màu: xanh là đang dịch, xám là tắt, đỏ là lỗi;
  - hai ô chọn thiết bị:
    - Nghe: "Bắt từ" liệt kê thiết bị **phát**, "Phát ra" liệt kê thiết bị phát;
    - Nói: "Mic" liệt kê thiết bị **thu**, "Phát vào" liệt kê thiết bị phát.
- **Ô chọn thiết bị.**
  - Danh sách được đọc lại mỗi lần mở ô chọn.
  - Thiết bị đang dùng được đánh dấu khi tên chứa `deviceMatch` (không phân biệt hoa thường; chuỗi
    rỗng thì không đánh dấu gì).
  - Chọn thiết bị thì vá đúng một trường `deviceMatch` trong file, **nạp thử bản vá trước khi ghi**.
    Bị luật từ chối thì báo lỗi và giữ nguyên file.
  - Ô chọn bị khoá khi chính chiều đó đang chạy; đổi thiết bị của chiều đang tắt vẫn được.
- **Thẻ Nói khi chưa có mục `speak`.** Thẻ vẫn hiện, ghi "chưa cấu hình", nút Bật bị mờ. Chọn mic là
  cách tạo mục `speak`. Nhãn của nút Bật ghi phím đang dùng.
- **Transcript.** Mặc định gập lại; mở ra là một ô cuộn hiện cả hai chiều. Ô tự cuộn xuống cuối, giữ
  tối đa 500 dòng gần nhất trong bộ nhớ. File log vẫn ghi đủ.
  *(Quyết định của người viết.)* Server không gửi câu trọn vẹn mà gửi **mảnh**, và mảnh gốc với mảnh
  dịch xen kẽ nhau, không khớp cặp. Giao thức cũng không có trường nào đánh dấu hết lượt mà bản C# đọc.
  Vì vậy UI không ghép cặp gốc–dịch. Cách hiển thị:
  - Mỗi dòng là một loạt mảnh **cùng loại** (gốc hoặc dịch) của cùng một chiều, nối liền nhau.
  - Khi mảnh loại kia tới thì bắt đầu dòng mới.
  - Dòng gốc màu nhạt, có nhãn mã ngôn ngữ; dòng dịch màu sáng.

  Phần ghép này nằm hoàn toàn ở UI. `protocol` và sự kiện `Transcript` không đổi, mỗi sự kiện vẫn là
  một mảnh.
- **Lỗi làm dừng dịch.** Hiện thành dải đỏ trong đúng thẻ của chiều đó, giữ lại tới khi người dùng bật
  lại hoặc bấm đóng. Cửa sổ tự đưa lên trước: nếu đang thu nhỏ thì khôi phục và xin focus, hoặc nhấp
  nháy taskbar. Dải lỗi của chiều nói luôn kèm câu: *"Bạn đang bị câm trong cuộc họp — đổi mic của app
  họp về mic thật."* Lỗi khi bật chiều nói cũng kèm câu này.
- **Kiểm tra thiết bị.** Đo 8 giây trên `capture.deviceMatch` của chiều nghe. Chạy ở nền, UI không bị
  đơ, có hiện đang đo. Kết quả hiện trong cửa sổ, cùng nội dung và cùng lời giải thích như hộp thoại
  cũ. Nút bị khoá khi chiều nghe đang chạy.
- **Mở thư mục log.** Tạo thư mục `logs` cạnh exe nếu chưa có, rồi mở bằng Explorer.
- **Màn ⚙ Cài đặt.**
  - Có các ô: `apiKey` (che ký tự, có nút hiện), `model`, `targetLanguageCode`,
    `echoTargetLanguage`, `gate.threshold`, `gate.hangoverMs`, `session.rotateAfterSeconds`; phần
    `speak` gồm `targetLanguageCode`, `echoTargetLanguage`, `pushToTalk.key`, `pushToTalk.tailMs`.
  - *(Quyết định của người viết.)* Khi chưa có mục `speak`, các ô của phần `speak` bị mờ, kèm dòng
    "Chọn mic ở thẻ Nói để bật phần này". Lý do: tạo mục `speak` mà chưa có mic thì luật kiểm từ chối,
    kéo theo hỏng cả lần Lưu.
  - Bấm Lưu thì **chỉ vá những trường đã đổi** so với lúc mở màn. *(Quyết định của người viết: không
    ghi khoá đang vắng thành giá trị mặc định, để giữ phân biệt "không ghi" với "ghi đúng mặc định",
    và để mặc định của bản sau, như tên model preview, vẫn có tác dụng.)* Sau đó nạp thử, rồi mới ghi.
    Lỗi luật hiện ngay dưới nút Lưu.
  - Lưu bị từ chối khi có chiều đang chạy.
- **Nguồn sự thật của cấu hình** *(quyết định của người viết)*.
  - File `settings.json` là nguồn sự thật duy nhất; bản trong bộ nhớ chỉ là bản đọc gần nhất.
  - App đọc lại file khi: khởi động, mở màn Cài đặt, và **mỗi lần bấm Bật**. Bấm Bật thì đọc file rồi
    chạy `ValidateBeforeStart`; lỗi thì không bật và hiện lỗi trong thẻ. Nhờ vậy, sửa tay `settings.json`
    rồi bấm Bật là ăn ngay.
  - Chiều đang chạy giữ bản cấu hình nó nhận lúc bật.
  - Nút "Tải lại cấu hình" của menu khay bỏ đi.
  - Thông điệp thiếu `apiKey` đổi đuôi "…rồi tải lại cấu hình" thành "…rồi điền vào ⚙ Cài đặt". Đây là
    thông điệp duy nhất bị đổi chữ.
- **Khởi động.**
  - Đọc `settings.json` cạnh exe.
  - Không có file thì tạo file mặc định giống `settings.json` đang ship.
  - File lỗi (JSON hỏng hoặc vi phạm luật) thì vẫn mở cửa sổ và hiện lỗi ở đầu, có nút "Mở
    settings.json" (mở bằng trình soạn thảo mặc định).
  - Trong lúc file lỗi, hai nút Bật vẫn bấm được nhưng sẽ báo lại lỗi, vì Bật luôn đọc lại file.
    Màn Cài đặt và các ô chọn thiết bị bị khoá, vì không vá được một file không đọc được. Sửa file
    bằng tay xong thì bấm Bật, hoặc mở lại Cài đặt, là app nhận ngay.
- **Đóng cửa sổ.** Dừng cả hai chiều (mỗi chiều chờ tối đa 5 giây) rồi thoát.
- **Dòng lệnh.** `live-translate.exe --probe [match] [seconds]` giữ nguyên hành vi cũ: ghi
  `probe-result.txt` cạnh exe, không mở cửa sổ. Exe build với `windows_subsystem = "windows"`.

## 7. Cấu hình

Giữ đúng định dạng `settings.json` hiện tại. Bảng khoá và mặc định có trong README, mục
"Cấu hình chiều nghe" và "Chiều nói".

- **Đọc:** cho phép comment `//`, `/* */` và dấu phẩy thừa. Tên khoá **không phân biệt hoa thường** ở
  mọi cấp. Khoá vắng thì lấy mặc định. Phân biệt "không ghi" với "ghi đúng giá trị mặc định".
- **Luật kiểm:** port nguyên `SettingsValidator`, gồm các luật chống hai `deviceMatch` có thể trỏ cùng
  thiết bị (chuỗi này chứa chuỗi kia) và chống vòng lặp chéo giữa `speak.output` với `capture`, giới
  hạn `rotateAfterSeconds < 540`, và các luật của phần `speak`. Có thêm kiểm `apiKey` trước khi bật.
  Thông điệp lỗi giữ nguyên tiếng Việt, trừ một chỗ đổi đuôi đã nêu ở mục 6, và **không bao giờ chứa
  apiKey hay nội dung file**.
- **Phím push-to-talk:** nhận MỘT phím đơn theo tên trong `System.Windows.Forms.Keys`, không phân biệt
  hoa thường. Tối thiểu phải có: `F1`–`F24`, `A`–`Z`, `D0`–`D9`, `NumPad0`–`NumPad9`, các phím điều
  hướng, `Pause`, `Scroll`, `Insert`, `Home`, `End`, `PageUp`, `PageDown`, `Oem*`. Tên được map sang
  mã VK. Từ chối tổ hợp, `None` và tên lạ; thông điệp lỗi kèm câu "Phím KHÔNG bị nuốt…".
- **Ghi:** vá cây JSON và giữ mọi khoá lạ. Khi vá, dùng tên khoá đang có (không phân biệt hoa thường)
  chứ không thêm khoá trùng nghĩa. Chưa có đối tượng lồng thì tạo mới. Giữ thứ tự khoá
  (`serde_json` với `preserve_order`). Comment trong file **sẽ mất khi ghi**, giống bản C#.
- **Áp chiều nói:** giống `SpeakSettings.ApplyTo`. Các trường của chiều nói đè lên; `apiKey`, `model`
  và `rotateAfterSeconds` dùng chung.

## 8. Xử lý lỗi

Giữ nguyên mọi đường lỗi của bản C#. Chỉ khác chỗ hiển thị: hộp thoại được thay bằng dải lỗi trong
thẻ (mục 6).

| Tình huống | Hành vi |
|---|---|
| Mất kết nối | Nối lại với backoff 1-2-4-8 giây; 5 lần hỏng liên tiếp thì dừng và báo |
| Close `1011` / `exhausted` | Dừng hẳn, không thử lại, báo "hết quota…" |
| Thiết bị bị rút giữa chừng | Dừng và báo "thiết bị âm thanh đã ngắt" |
| Không tìm thấy thiết bị | Không bật, báo kèm danh sách thiết bị đang có |
| Hai thiết bị phân giải cùng tên (chiều nghe) | Không bật, báo nguy cơ vòng lặp |
| Mở thiết bị lỗi (đang bận) | Không bật, trả lại mọi thứ đã mượn, báo lỗi |
| Engine panic | Bắt lại (`JoinHandle` trả lỗi), coi như tự chết kèm lý do, không sập app |

## 9. Kiểm thử

- **Unit test:** port toàn bộ 15 file test (mục 5.1), thêm test cho hàm khớp tên thiết bị và bảng tên
  phím. Mọi test phải xanh trước khi làm UI.
- **Chạy thật lõi bằng `lt-cli` (trước khi làm UI):**
  1. Chiều nghe 10 phút qua ít nhất một lần xoay phiên. Transcript liền mạch, không có 1008/1011.
  2. Lưu lượng gửi lên ≤ 32 kB/s trung bình. Có cổng im lặng thì thấp hơn hẳn khi không ai nói.
  3. Chiều nói: nhả phím giữa câu mà câu cuối vẫn ra. Dùng bước này để đo và chốt hằng độ trễ
     resampler.
- **Checklist tay trên app hoàn chỉnh:** chạy lại toàn bộ checklist tay ở spec chiều nói §7 (6 bước) và
  các bước tương ứng của spec chiều nghe §8, cộng thêm:
  - `settings.json` cũ đang dùng với bản C# chạy được với bản Rust mà không phải sửa;
  - chọn thiết bị và lưu cài đặt không làm mất khoá lạ;
  - rút tai nghe khi đang dịch thì dải đỏ hiện ra và cửa sổ nổi lên;
  - Kiểm tra thiết bị không làm đơ cửa sổ.

  Kết quả ghi vào `docs/superpowers/specs/2026-12-15-live-translate-rust-run.txt`.

## 10. Bố trí trong repo

```
rust/
  Cargo.toml          workspace
  lt-core/            lõi, có test
  lt-cli/             binary console phục vụ phát triển, không ship
  lt-app/             cửa sổ iced, ra live-translate.exe
```

Build: `cargo build --release -p lt-app`. File ship gồm `live-translate.exe` và `settings.json`.
`rust/target/` được thêm vào `.gitignore`.

## 11. Để người xây dựng tự quyết

- Phiên bản cụ thể của iced (dùng bản stable mới nhất) và cách nối channel engine vào iced
  (`Subscription` hay `Task`).
- Cách tổ chức thread âm thanh, và cách bộ đệm vòng chia sẻ dữ liệu giữa thread thu/phát và vòng gửi
  (một ring buffer có khoá là đủ).
- Crate đọc JSON có comment.
- Màu sắc và khoảng cách cụ thể. Giữ theme tối giống mockup.
- Tên crate, tên module và chi tiết API nội bộ, miễn đúng ranh giới ở mục 5 và 6.
