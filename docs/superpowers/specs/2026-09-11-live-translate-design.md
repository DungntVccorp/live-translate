# Thiết kế: dịch trực tiếp âm thanh cuộc họp qua Gemini Live

Ngày: 2026-09-11
Trạng thái: spike ĐÃ ĐẠT 2026-09-11 (mục 2) — sẵn sàng lập kế hoạch thực thi
Quan hệ: sản phẩm thứ hai trong cùng solution, độc lập với `2026-08-18-virtual-mic-tts-design.md`

## 1. Bối cảnh và mục tiêu

Trong cuộc họp tiếng Anh, người dùng cần nghe nội dung bằng tiếng Việt theo thời gian thực.
Google phát hành `gemini-3.5-live-translate-preview`: nhận stream audio, trả về stream audio
đã dịch, qua một WebSocket hai chiều.

Máy đã có sẵn hai mảnh ghép: VB-CABLE (yêu cầu của app micro ảo) và toàn bộ lớp bọc NAudio
để liệt kê, khớp tên và resample thiết bị WASAPI.

### Mục tiêu

- Nghe được bản dịch tiếng Việt của âm thanh cuộc họp, độ trễ đủ thấp để theo kịp.
- Sống sót qua cuộc họp dài hơn trần phiên của API mà không mất tiếng.
- Không đụng tới app micro ảo TTS đang chạy được.
- Không trả tiền cho sự im lặng.

### Ngoài phạm vi v1

- **Chiều ngược** (tiếng Việt của người dùng → tiếng Anh vào micro ảo). Đã khảo sát và có
  đường đi rõ ràng — xem **mục 10** — nhưng cần cài thêm một cable độc lập, nên không nằm trong
  v1. v1 **khoét sẵn hai chỗ trừu tượng** để chiều 2 không phải mổ lại lớp điều phối: xem 3.7.
  *Cập nhật 2026-10-12:* chiều 2 đã thiết kế, đích là **tiếng Nhật** — xem
  `2026-10-12-live-translate-speak-design.md`.
- **Cửa sổ phụ đề.** Transcript được API trả về miễn phí và v1 có ghi lại, nhưng chỉ vào file.
  Thêm cửa sổ sau này chỉ là gắn thêm người tiêu thụ vào dữ liệu đã chạy qua đúng chỗ.
- **Nén ngữ cảnh** (`contextWindowCompression`). Xoay phiên chủ động đã giải quyết trần thời
  gian; nén giải quyết trần token, mà model này không sinh văn bản dài nên chưa chạm tới.
- **Chọn thiết bị bằng UI.** Khớp theo chuỗi trong `settings.json`, giống app TTS.

## 2. Số liệu đo được từ spike

Đo ngày 2026-09-11 trên Windows 11 Pro 10.0.26200, key AI Studio, một lần chạy liên tục
20 phút (1.200,8s) và hai lần chạy ngắn 58–61s. Code spike là đồ bỏ, không nằm trong repo.

### 2.1 Đường capture

| Đo | Kết quả |
|---|---|
| Mix format `CABLE Input` | 48000 Hz, 2 kênh, IEEE float 32-bit |
| Tốc độ loopback | **383.808 B/s, liên tục không ngắt** |
| Biên độ khi không có gì phát | **0,0000 tuyệt đối** |
| Biên độ khi TTS đọc | 0,9699 |
| Loopback trên endpoint tai nghe khi rảnh | **không một sự kiện nào** (file WAV 58 byte, chỉ header) |
| Render vào `CABLE Input`, bắt loopback trên `CABLE In 16ch` | **0,9699 — đúng bằng biên độ đo trực tiếp** |

Phát hiện quan trọng nhất của cả spike nằm ở dòng thứ năm. VB-CABLE **giữ stream sống vĩnh
viễn** và bơm silence ở full rate, khác hẳn endpoint phần cứng vốn im hẳn khi rảnh. Mọi cơ
chế tiết kiệm dựa trên "cable rảnh thì không có dữ liệu" đều không bao giờ kích hoạt.

Dòng cuối trả lời một câu hỏi khác, dành cho mục 10: **`CABLE In 16ch` không phải sợi cable thứ
hai.** Nó là cổng vào thứ hai của cùng một sợi — tín hiệu render vào `CABLE Input` hiện nguyên
biên độ trên loopback của nó. Máy hiện chỉ có **một** đường ống ảo.

### 2.2 Vòng đời phiên

| | Phiên #1 | Phiên #2 |
|---|---|---|
| `goAway` đầu tiên | 540,7s | 540,6s |
| `goAway` nhắc lại | 558,1s | (không) |
| Bị server abort | 608,1s | 590,6s |
| Abort trừ `goAway` cuối | **50,0s** | **50,0s** |

`goAway` bắn ở **9:00,6 vào mỗi phiên**, lệch 0,1s giữa hai lần đo. `timeLeft` luôn là chuỗi
`"50s"` và là đếm ngược thật — nhưng tính từ lần `goAway` **mới nhất**, nên hạn bị đẩy lùi mỗi
lần server nhắc lại. Phiên #1 nhận `goAway` hai lần, đúng lần thứ hai rơi vào lúc có tiếng trở
lại; phiên #2 lúc đó im và chỉ nhận một lần. Giả thuyết: `goAway` được nhắc lại khi còn lưu
lượng. Hai điểm dữ liệu, chưa đủ gọi là kết luận — nhưng đủ để **không bao giờ hẹn giờ theo
`timeLeft` nhận được lần đầu**.

Cả hai phiên đều chết bằng:

```
1008 PolicyViolation — Connection aborted because the client failed to close
the connection after receiving a GoAway signal once the session duration...
```

**Đóng kết nối sau `goAway` là nghĩa vụ của client.** Không tài liệu nào của Google mà nhóm
đọc có nói điều này; chỉ lộ ra khi để phiên chạy quá 9 phút.

Nối lại bằng `sessionResumption.handle`: **0,21s để mở, 0,83s tới `setupComplete`**.
Nhận được 90 handle trong 20 phút, luôn có handle mới trong tay.

### 2.3 Chi phí

| Đo | Kết quả |
|---|---|
| Cổng năng lượng chặn (duty cycle ~11%) | **86,8%** |
| Gửi lên thực tế | 4.067.200 byte = **127s tiếng** |
| Tổng thời lượng thực đọc | 4 × 33,4s = **133,6s** |
| Suy ra | 198 KB/phút, **11,6 MB/giờ** |
| Ước ở cuộc họp mật độ nói ~50% | ~55 MB/giờ |
| Chiều về | 55,8 MB = 1.162,5s tiếng trên phiên 1.200,8s = **96,8% đồng hồ thực** |

Cổng lọc gần như chính xác phần có tiếng (127s gửi so với 133,6s thực đọc — chênh lệch là
phần đầu câu dưới ngưỡng và phần đuôi hangover cắt vào). Không có cổng, con số là ~115 MB/giờ
bất kể có ai nói hay không.

**Chiều về không được lọc và không lọc được.** Model stream audio liên tục suốt phiên kể cả khi
client không gửi gì — ~172 MB/giờ tải xuống thường trực. Đây không phải chi phí token nhưng là
băng thông và CPU phải tính vào.

### 2.4 Sự cố đo được, giữ lại làm chứng cứ

Một bản spike đặt nhịp gửi bằng `BufferedWaveProvider.BufferedDuration` thay vì đồng hồ thực.
Vì `ReadFully = true` khiến resampler không bao giờ cạn (nó tự đệm silence), vòng lặp chạy hết
tốc độ mạng: **gửi 213 kB/s thay vì 32 kB/s — gấp 6,7 lần** — và ăn `1011 Resource has been
exhausted` ở giây thứ 19. Xem mục 3.5.

### 2.5 Chất lượng và độ trễ

122 lượt transcript gốc / 120 lượt dịch trong 20 phút. Khoảng cách transcript gốc → transcript
dịch: **0,14–0,35s**. Đây không phải độ trễ miệng-tới-tai; transcript gốc bản thân nó đã trễ so
với lúc lời được nói ra, log không đo được phần đó. Người dùng đã nghe trực tiếp qua tai nghe
và xác nhận theo kịp.

Mẫu chất lượng (số liệu giữ nguyên, cú pháp tiếng Việt tự nhiên):

| Gốc | Dịch |
|---|---|
| still times out under heavy load | vẫn bị hết thời gian … khi tải nặng |
| roughly once every 200 requests | khoảng một lần mỗi **200** yêu cầu |
| Does anyone have concerns about that timeline? | Có ai có lo ngại gì về mốc thời gian đó không? |

## 3. Quyết định kiến trúc

### 3.1 Routing đảo chiều, và hệ quả phải chấp nhận

`WasapiLoopbackCapture` trên endpoint X bắt **bản trộn của mọi thứ** render ra X. Nên endpoint
capture và endpoint phát **buộc phải khác nhau**, nếu không bản dịch tự quay vào API thành vòng
lặp vô hạn. Đây là ràng buộc kiến trúc, không phải chi tiết cấu hình.

```
App họp: loa ra ──▶ CABLE Input ──loopback──▶ [LiveTranslate] ──▶ Gemini
                                                     │
App họp: mic ◀── Microphone (thật)     Headphones ◀──┘
```

**App họp phải lấy micro thật, không phải `CABLE Output`.** VB-CABLE chỉ là một đường ống:
`CABLE Input` đổ thẳng sang `CABLE Output`. Nếu app họp vừa phát ra `CABLE Input` vừa lấy mic
là `CABLE Output`, tiếng người bên kia đi thẳng trở lại mic của chính nó và họ nghe vọng lại
chính mình.

**Hệ quả đã chấp nhận:** micro ảo TTS và dịch trực tiếp **loại trừ nhau**, vì cả hai tranh cùng
một ống VB-CABLE. Hai ca dùng khác nhau nên đánh đổi này chấp nhận được. Cách thoát duy nhất là
cài cable thứ hai — không làm trong v1.

### 3.2 Exe riêng, tách thư viện dùng chung

```
src/VirtualMicTts.Core/     MỚI — class library
    Audio/  IAudioDeviceCatalog, IAudioOutputDevice, WasapiDeviceCatalog,
            DeviceMatcher, IWaveFormatAdapter, MediaFoundationWaveFormatAdapter
src/VirtualMicTts/          tham chiếu Core
src/LiveTranslate/          MỚI — WinExe, tham chiếu Core + NAudio
tests/VirtualMicTts.Tests/  đổi tham chiếu sang Core
tests/LiveTranslate.Tests/  MỚI
```

Hai exe độc lập: sửa app TTS không làm hỏng app dịch. Lớp bọc NAudio dùng chung thật sự nên
nằm ở thư viện, không nhân bản.

`AudioRouter` **ở lại** `VirtualMicTts`. Nó phát trọn một `byte[]` rồi kết thúc — đúng cho TTS
một lượt, sai hoàn toàn cho stream sống dài. Đưa lên Core chỉ để gọi là dùng chung thì hoá ra
dùng chung một thứ không ai dùng.

### 3.3 Xoay phiên chủ động ở 510s

Đóng và mở lại phiên ở **510s (8:30)**, trước mốc `goAway` 540,6s đo được, chừa 30s biên.
Vì ta chủ động đóng nên không bao giờ chạm `PolicyViolation`, và đường chính không phải xử lý
`goAway` chút nào. Vẫn bắt `goAway` làm lưới an toàn phòng khi Google đổi mốc.

Phương án hai phiên chồng lấn đã bị loại: nó giải quyết một vấn đề mà thiết kế này không có —
xem đoạn ngay dưới — đổi lại hai socket sống song song và câu hỏi gửi chunk vào socket nào.

**Hở khi xoay phiên không làm mất tiếng.** Trong lúc phiên cũ chết, capture vẫn bơm vào buffer
10 giây, và bộ đếm nhịp (3.5) vẫn cộng ngân sách. Khi phiên mới mở sau ~0,8s, vòng gửi đẩy nốt
phần tồn rồi bắt kịp. Buffer 10s so với hở 0,83s là biên 12 lần.

### 3.4 Cổng năng lượng là lõi, không phải tối ưu

Do 2.1: VB-CABLE không bao giờ rảnh. Không có cổng thì client stream silence lên Gemini suốt
cuộc họp. Cổng đo biên độ đỉnh từng chunk 100ms, kèm **hangover 600ms** để không cắt đuôi từ
cuối câu.

Ngưỡng là **núm hiệu chuẩn, không phải hằng số**. Trên VB-CABLE im lặng là số 0 chính xác nên
ngưỡng nào cũng tách sạch — nhưng đó là vì nguồn đo là TTS nội bộ. Trong cuộc họp thật, tiếng
phòng của người bên kia lọt qua cable dưới dạng nhiễu mức thấp chứ không phải zero. Mặc định
0,005; phơi ra trong `settings.json`.

### 3.5 Nhịp gửi bám đồng hồ thực

`due = elapsed × 32000` byte. Không gửi khi tổng đã sản xuất vượt ngân sách này.

Đây là bài học mua bằng sự cố 2.4. Chặn nhịp bằng mức đầy của buffer **không hoạt động**, vì
`ReadFully = true` khiến resampler tự đệm silence khi cạn và không bao giờ trả 0. Mà bỏ
`ReadFully` cũng không được: `MediaFoundationTransform` đóng băng vĩnh viễn ở trạng thái
end-of-stream ngay khi nguồn trả 0 byte một lần. Hai cái bẫy kẹp nhau, lối ra là đồng hồ.

Ngân sách theo thời gian trôi cũng chính là thứ cho phép bắt kịp sau khi xoay phiên (3.3).

### 3.6 Đóng WebSocket trước khi chờ vòng nhận

Vòng nhận chỉ thoát khi server đóng. Nếu `await` nó trước rồi mới gọi `CloseAsync`, hai bên chờ
nhau và tiến trình treo cho tới khi server tự abort — spike đã mắc đúng lỗi này và chạy quá
giờ 4 phút. Thứ tự đúng: `CloseAsync` trước, `await` vòng nhận sau, kèm timeout 2s.

### 3.7 Hai chỗ trừu tượng khoét sẵn cho chiều 2

Chiều 2 (mục 10) dùng lại nguyên vẹn `EnergyGate`, `WirePacer`, `LiveMessages`, `SessionClock`,
`LiveSession` và `TranslateEngine`. Đúng hai thứ khác nhau:

| | Chiều 1 | Chiều 2 |
|---|---|---|
| Nguồn | `WasapiLoopbackCapture` trên `CABLE Input` | `WasapiCapture` trên micro thật |
| Đích | `WasapiOut` ra tai nghe | `WasapiOut` ra `CABLE-A Input` |

Nên v1 định nghĩa hai giao diện nhỏ ngay từ đầu, dù mỗi cái chỉ có một hiện thực:

- `IAudioChunkSource` — `int Read(byte[] chunk)`, trả PCM 16kHz mono. `LoopbackSource` hiện thực.
- `IAudioSink` — `void Write(byte[] pcm24k)`. `TranslateStreamPlayer` hiện thực.

Đây là **ngoại lệ có chủ ý** với nguyên tắc không tạo giao diện cho một hiện thực. Hiện thực thứ
hai đã biết chắc sẽ có, đã biết hình dạng, và tốn hai file. Không khoét thì `TranslateEngine` gắn
cứng vào loopback và tai nghe, và chiều 2 phải mổ đúng lớp điều phối.

## 4. Giao thức dây

Kiến thức dưới đây **trái tài liệu chính thức ở hai điểm** và mua được bằng lỗi server thật.
Nó nằm tập trung trong `LiveMessages` và được khoá bằng test, để không ai vô tình "sửa cho
đúng doc".

```
wss://generativelanguage.googleapis.com/ws/
  google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent?key=<API_KEY>
```

**Xác thực.** API key đi qua `?key=`. **Không đoán dạng key theo tiền tố**: AI Studio phát cả
key dạng `AIza…` (39 ký tự) lẫn dạng `AQ.A…` (53 ký tự). Đoán theo tiền tố rồi đẩy key dạng
thứ hai vào `?access_token=` sẽ ăn `1008 — Method doesn't allow unregistered callers`.
`?access_token=` chỉ dành cho ephemeral token, thứ v1 không dùng.

**Setup — tin nhắn đầu tiên:**

```json
{"setup": {
  "model": "models/gemini-3.5-live-translate-preview",
  "generationConfig": {
    "responseModalities": ["AUDIO"],
    "translationConfig": {"targetLanguageCode": "vi", "echoTargetLanguage": true}
  },
  "inputAudioTranscription": {},
  "outputAudioTranscription": {},
  "sessionResumption": {"handle": "<handle gần nhất>"}
}}
```

⚠️ **`inputAudioTranscription` và `outputAudioTranscription` nằm ở cấp `setup`, KHÔNG trong
`generationConfig`.** Tài liệu để chúng trong `generationConfig`; server trả lời:
`1007 InvalidPayloadData — Unknown name "inputAudioTranscription" at 'setup.generation_config'`.

`sessionResumption` chỉ gắn khi thực sự có handle.

`echoTargetLanguage: true` — khi người nói đã dùng đúng tiếng đích thì model nhại lại nguyên
văn thay vì im lặng. Đúng cho cuộc họp lẫn Việt–Anh.

**Gửi audio** — chunk 100ms = **3200 byte** (16kHz mono 16-bit LE):

```json
{"realtimeInput": {"audio": {"data": "<base64>", "mimeType": "audio/pcm;rate=16000"}}}
```

**Nhận:**

| Trường | Nội dung |
|---|---|
| `serverContent.modelTurn.parts[].inlineData.data` | base64 PCM **24kHz** mono 16-bit LE |
| `serverContent.inputTranscription.text` / `.languageCode` | lời gốc |
| `serverContent.outputTranscription.text` | lời dịch |
| `sessionResumptionUpdate.newHandle` | handle nối lại, tự gửi, không cần xin |
| `goAway.timeLeft` | chuỗi, đo được luôn là `"50s"` |
| `setupComplete` | phiên sẵn sàng |

Vào 16kHz, ra 24kHz — bất đối xứng, resample hai chiều với hai hệ số khác nhau.

Model **chỉ nhận audio**. Không nhận text, không dùng tool được.

## 5. Thành phần

### 5.1 Thuần logic — test được, không phần cứng, không mạng

| Lớp | Trách nhiệm |
|---|---|
| `EnergyGate` | đỉnh từng chunk + hangover → cho qua hay chặn |
| `WirePacer` | ngân sách `elapsed × 32000`; chặn vượt real-time, cho bắt kịp sau hở |
| `LiveMessages` | dựng setup JSON (có/không handle); parse frame → transcript / audio / goAway / handle / setupComplete |
| `SessionClock` | xoay ở 510s; `goAway` kích xoay sớm |

### 5.2 Chạm phần cứng và mạng — mỏng, không unit-test

| Lớp | Trách nhiệm |
|---|---|
| `LoopbackSource` : `IAudioChunkSource` | `WasapiLoopbackCapture` + buffer 10s + resample → 16kHz mono; `Read(chunk)` |
| `TranslateStreamPlayer` : `IAudioSink` | buffer 24kHz mono + adapter → mix format; một `WasapiOut` sống dài |
| `LiveSession` | `ClientWebSocket`: nối, setup, gửi chunk, vòng nhận, đóng đúng thứ tự |
| `TranslateEngine` | điều phối: xoay phiên, bơm chunk, định tuyến audio và transcript |

`TranslateEngine` chỉ nhìn thấy `IAudioChunkSource` và `IAudioSink`, không bao giờ nhìn thấy
`WasapiLoopbackCapture` hay tên thiết bị — đó là điều kiện để chiều 2 (mục 10) chỉ phải thêm hai
hiện thực chứ không phải sửa lớp điều phối. Xem 3.7.

### 5.3 Vỏ

`TrayApp` — menu: Bật/Tắt dịch · **Bắt từ ▸** · **Phát ra ▸** · Kiểm tra thiết bị · Mở log ·
Tải lại cấu hình · Thoát.
`Program` — nạp cấu hình và nối dây.

"Kiểm tra thiết bị" giữ lại đúng phép đo `probe` của spike: đếm byte loopback và biên độ đỉnh
trong vài giây. Đây là công cụ chẩn đoán rẻ nhất cho mọi báo lỗi "không nghe thấy gì".

**Hai submenu chọn thiết bị.** Cả hai liệt kê thiết bị *phát* — nghe ngược đời với "Bắt từ",
nhưng đúng: ta bắt loopback, tức là bắt cái đang được phát ra một endpoint (3.1). Danh sách
dựng lại mỗi lần mở menu, vì cắm tai nghe giữa cuộc họp là chuyện thường. Ba luật:

- **Vá file, không ghi đè.** `SettingsWriter.PatchDeviceMatch` sửa đúng một trường trong cây
  JSON. Tuần tự hoá `AppSettings` ngược ra file sẽ lặng lẽ xoá `apiKey` và mọi khoá bản này chưa
  biết tới — người dùng mất key chỉ vì bấm đổi tai nghe.
- **Thử nạp trước khi ghi.** Nạp là nơi luật chạy (ví dụ hai `deviceMatch` trùng nhau). Ghi
  trước rồi mới biết bị từ chối thì file và cấu hình trong bộ nhớ lệch nhau, và lần khởi động
  sau app không bật được mà không rõ vì sao.
- **Đang dịch thì từ chối**, như "Tải lại cấu hình" và "Kiểm tra thiết bị".

### 5.4 Luồng

```
CABLE Input ─loopback─▶ LoopbackSource ─3200B/100ms─▶ EnergyGate ─▶ WirePacer ─▶ LiveSession ─ws─▶ Gemini
                                                                                      │
Headphones ◀─ TranslateStreamPlayer ◀─ PCM 24kHz ◀──────────────────────────────────┘
                                        └─▶ TranscriptLog ─▶ logs/2026-09-11_153452.log
```

## 6. Cấu hình

`settings.json` cạnh exe, cùng cơ chế tải lại như app TTS.

| Khoá | Mặc định | Ghi chú |
|---|---|---|
| `apiKey` | `""` | **rỗng khi ship**; không bao giờ ghi vào log |
| `model` | `"models/gemini-3.5-live-translate-preview"` | xem ghi chú dưới bảng |
| `targetLanguageCode` | `"vi"` | BCP-47 |
| `echoTargetLanguage` | `true` | xem mục 4 |
| `capture.deviceMatch` | `"CABLE Input"` | khớp chuỗi con |
| `output.deviceMatch` | `"Headphones"` | **phải khác** capture, xem 3.1 |
| `gate.threshold` | `0.005` | núm hiệu chuẩn, xem 3.4 |
| `gate.hangoverMs` | `600` | |
| `session.rotateAfterSeconds` | `510` | 30s biên trước mốc 540,6s đo được |

Từ chối bật nếu `capture.deviceMatch` và `output.deviceMatch` khớp cùng một thiết bị — đó là
vòng lặp phản hồi, phải chặn ở cấu hình chứ không để người dùng tự phát hiện bằng tai.

**Vì sao `model` là một chuỗi chứ không phải một danh sách chọn.** Tài liệu Live Translate của
Google liệt kê **đúng một** model hỗ trợ `translationConfig`. Các live model khác
(`gemini-2.5-flash-live-preview`, `gemini-3.1-flash-live-preview`) là model hội thoại audio
chung: đưa `translationConfig` vào là server trả `1007 InvalidPayloadData` — đúng lỗi mà
mục 4 đã ghi là tài liệu và hành vi thật trái nhau, mua bằng lần chạy thật.

Nên một menu "chọn model" hôm nay chỉ có một mục, và danh sách đó tự hỏng mỗi khi Google ra bản
mới. Cái đáng làm là để **đổi tên bằng tay trong `settings.json`**: đây là bản *preview*, tên
chắc chắn đổi, và khi đó sửa một dòng thay vì build lại exe. Ta chỉ chặn `model` rỗng — không
kiểm tra danh sách hợp lệ, vì không có danh sách để kiểm, và tên sai thì server trả lỗi ngay
lúc bắt tay với đúng tên model trong thông điệp, rõ hơn bất kỳ thông điệp từ chối nào của ta.

## 7. Xử lý lỗi

| Tình huống | Xử lý |
|---|---|
| WS đứt bất ngờ | nối lại bằng handle mới nhất, **backoff luỹ thừa 1-2-4-8s**; quá 5 lần liên tiếp thì tắt và báo tray. Ngân sách thật: **~15 giây** |
| `1011 Resource exhausted` | **dừng hẳn**, báo rõ. Nối lại vòng lặp chỉ đốt thêm quota |
| `1008 PolicyViolation` | ghi log là bug của ta — 3.3 lẽ ra đã ngăn nó |
| Thiếu `apiKey` | báo lúc bấm Bật, không crash, không ghi key ra log |
| Không thấy thiết bị | báo kèm danh sách thiết bị đang hoạt động |
| Hai deviceMatch trùng nhau | từ chối bật, xem mục 6 |
| Thiết bị âm thanh ngắt giữa chừng | dừng hẳn và báo. `WasapiOut` gắn cứng vào `MMDevice` đã chết nên cắm lại không cứu được |

**"Báo" nghĩa là gì.** Mọi dòng trong bảng trên nói "báo" đều phải hiện **hộp thoại**, không chỉ
đổi chữ tooltip ở khay hệ thống. Người dùng đang *nghe* chứ không nhìn khay, nên một lỗi chỉ đổi
tooltip là một lỗi không được báo. Cụ thể: `TranslateEngine.FailureReason` giữ lý do dừng, khối
`finally` **không** được ghi đè trạng thái lỗi bằng "Đã tắt", và `TrayApp.Finished` đọc lý do đó
rồi hiện hộp thoại. Đường này bắt cả hai kiểu hỏng: `Task` fault, và engine tự dừng có chủ đích
qua `Fail()` — kiểu thứ hai kết thúc *bình thường* nên không có ngoại lệ nào để mà bắt.

**Ngân sách thời gian khi mất mạng — điểm còn để ngỏ, và con số thật nhỏ hơn tưởng.** Điều kiện
bỏ cuộc đếm *số lần hỏng liên tiếp* (5), không phải *thời gian hỏng liên tiếp*.

Đếm cho đúng: `ShouldRetry` tăng bộ đếm **trước** khi so sánh (`++_failures < 5`), nên khi bộ
đếm chạm 5 nó trả false và code rẽ thẳng sang `Fail()`. Nghĩa là `Backoff` chỉ bao giờ được gọi
với 1, 2, 3, 4 — chuỗi chờ thật là 1+2+4+8 = **~15 giây**, không phải 31. Nấc 16 giây đã viết
sẵn nhưng là code chết ở hằng số hiện tại.

Một lần WiFi chuyển access point là 10-30 giây, nên 15 giây **có thể không đủ**. Hai đường sửa,
cả hai đều cần quyết định của người dùng vì đây là con số nằm trong đặc tả:

- Rẻ nhất: nâng `MaxConsecutiveFailures` từ 5 lên 6 → ngân sách thành ~31 giây, không đụng gì khác.
- Đúng hình dạng hơn: đổi điều kiện bỏ cuộc từ *đếm lần* sang *hạn thời gian* (ví dụ 60 giây hỏng
  liên tục). Thay đổi hình dạng của luật, kéo theo sửa `ReconnectPolicy` và test của nó.

## 8. Kiểm thử

Unit test cho toàn bộ 5.1:

- `EnergyGate` — im thì chặn; có tiếng thì qua; hangover giữ mở đúng 600ms rồi đóng.
- `WirePacer` — không cho vượt real-time; sau hở 1s thì cho đẩy đúng phần tồn rồi thôi.
- `LiveMessages` — setup có và không có handle; parse `goAway`, transcript, audio, handle,
  `setupComplete`. Test này khoá hai điểm trái tài liệu ở mục 4.

  ⚠️ **Chưa có frame JSON thô nào được lưu lại.** Spike chỉ in giá trị đã parse; log kèm theo
  (`2026-09-11-live-translate-spike-run.log`) là bằng chứng về vòng đời phiên và thời điểm, không
  phải về hình dạng tin nhắn. Hình dạng ở mục 4 suy ra từ việc parse thành công và từ thông điệp
  lỗi của server, đủ chắc để viết test nhưng không phải bản ghi nguyên văn.

  Việc đầu tiên của kế hoạch thực thi: chạy một phiên ngắn có ghi **frame nguyên văn** vào
  `tests/LiveTranslate.Tests/Fixtures/`. Một phiên 60s bắt được `setupComplete`, transcript vào
  và ra, audio, và `sessionResumptionUpdate`. Riêng `goAway` chỉ xuất hiện sau 9 phút, nên hoặc
  chấp nhận một lần chạy dài, hoặc viết fixture của nó theo hình dạng đã suy ra và ghi rõ trong
  test rằng nó là dựng lại chứ không phải bắt được.
- `SessionClock` — xoay ở 510s; `goAway` kích xoay sớm; không xoay hai lần cho một phiên.

Không unit-test tầng WASAPI và WebSocket. Thay vào đó là menu "Kiểm tra thiết bị" (5.3) và
một lần chạy tay dài hơn 10 phút để thấy ít nhất một lần xoay phiên trước khi phát hành.

## 9. Rủi ro còn lại

1. **Mốc 540,6s là quan sát trên hai phiên, không phải cam kết của Google.** Nếu họ rút ngắn
   xuống dưới 510s, lưới an toàn `goAway` sẽ đỡ. Nếu họ rút xuống rất ngắn, xoay phiên trở nên
   thường xuyên và cần đo lại.
2. **Model đang là `preview`.** Tên model và hình dạng `translationConfig` có thể đổi. Tập
   trung trong `LiveMessages` chính là để chỗ đổi nằm một nơi.
3. **Ngưỡng cổng chưa đo trên nguồn thật.** Mọi phép đo dùng TTS nội bộ, nơi im lặng là số 0
   tuyệt đối. Cuộc họp thật có sàn nhiễu; ngưỡng có thể phải nâng.
4. **Chiều về ~172 MB/giờ không lọc được.** Chưa phải vấn đề trên mạng có dây, có thể là vấn đề
   trên 4G.
5. **apiKey nằm trong query string của URL WebSocket — đã đo là không rò qua ngoại lệ.** Vì
   `BuildUrl` nhét key vào `?key=`, mọi ngoại lệ trồi lên từ `ClientWebSocket.ConnectAsync` đều
   là chỗ key có thể lọt ra log. Đo ngày 2026-09-14 trên .NET 8, ba kiểu hỏng thật sự xảy ra —
   bị từ chối kết nối, DNS thất bại, và host thật trả 404 thay vì 101 — kết quả: `ex.Message`,
   `ex.ToString()` và mọi `InnerException.Message` đều KHÔNG chứa key lẫn chuỗi `?key=`. .NET
   chỉ nói tới host:port. Rủi ro còn lại là nếu một bản .NET sau này đổi cách dựng thông điệp;
   nghi ngờ thì đo lại bằng key giả chứ đừng suy đoán.

## 10. Mở rộng hai chiều (v2, chưa làm)

> **Đã thay thế bởi `2026-10-12-live-translate-speak-design.md`.** Bản mới đổi đích sang tiếng
> Nhật, chạy hai engine trong một tiến trình, và bỏ bypass (10.2.3) cùng nghe lại bản dịch
> (10.2.4). Phần dưới giữ lại làm lịch sử khảo sát.

Chiều 2: giọng tiếng Việt của người dùng → tiếng Anh → micro của app họp.

### 10.1 Điều kiện tiên quyết — phải có cable thứ hai

Hai chiều tranh nhau đúng một sợi VB-CABLE:

| Chiều | App họp cần | Ta cần sợi cable để |
|---|---|---|
| 1 | **loa ra** = `CABLE Input` | bắt loopback trên đó |
| 2 | **mic vào** = `CABLE Output` | render tiếng Anh vào `CABLE Input` |

`CABLE Input` đổ thẳng sang `CABLE Output`. Nếu app họp vừa phát ra vừa lấy mic từ cùng sợi thì
tiếng người bên kia vọng ngược về chính họ; và tiếng Anh ta bơm vào sẽ bị chiều 1 bắt lại rồi
dịch ngược sang tiếng Việt trong tai người dùng.

`CABLE In 16ch` không cứu được — đo ở 2.1, nó là cổng vào thứ hai của cùng một sợi.
**Phải cài VB-CABLE A+B của VB-Audio.** Đây là giới hạn định tuyến, không phải thứ code giải
quyết được.

```
App họp loa ra ─▶ CABLE Input ─loopback─▶ [chiều 1] ─▶ Gemini(vi) ─▶ Headphones
Micro thật ────────────capture─────────▶ [chiều 2] ─▶ Gemini(en) ─▶ CABLE-A Input
                                                                          │
                                        App họp mic ◀── CABLE-A Output ◀──┘
```

Mỗi chiều một sợi, không giẫm chân nhau. Chiều 1 bắt `CABLE Input` nên không nghe thấy gì của
chiều 2 — không có vòng lặp.

### 10.2 Quyết định

1. **Push-to-talk.** Chỉ gửi khi người dùng chủ động giữ phím. Không dịch câu lẩm bẩm, không
   dịch người ngồi cạnh, không dịch tiếng gõ phím. Tái dùng `KeyCombo` và `HotkeyListener` của
   app TTS.
2. **Phiên chiều 2 giữ ấm, không mở theo mỗi lần bấm.** Mở phiên mất 0,83s (đo ở 2.2); bấm rồi
   mới mở thì cắt đầu mỗi câu. Cổng đặt ở tầng **gửi**, không ở tầng **kết nối**. Giá phải trả:
   phiên rỗi vẫn tải xuống liên tục (2.3).
3. **Chế độ bypass.** Một phím đưa thẳng micro thật sang `CABLE-A Input`, không qua Gemini. Đây
   là đường thoát khi dịch hỏng: app họp chỉ nghe `CABLE-A Output` nên nếu chiều 2 chết mà không
   có bypass thì người dùng **câm hoàn toàn**. Ta không điều khiển được app họp, nhưng điều khiển
   được thứ chảy vào cable.
4. **Nghe lại bản dịch của chính mình**, âm lượng thấp, qua tai nghe. Không có nó thì người dùng
   không biết mình có đang được nghe hay không. An toàn vì chiều 1 bắt `CABLE Input` chứ không
   bắt tai nghe.
5. **Ngưỡng cổng tách riêng từng chiều.** Trên VB-CABLE im lặng là số 0 tuyệt đối (2.1); trên
   micro thật có sàn nhiễu. Một con số dùng chung sẽ sai ở một trong hai chỗ. Với push-to-talk,
   ngưỡng chiều 2 chỉ còn là lưới lọc phụ — phím mới là tín hiệu chính.

### 10.3 Chi phí

Hai phiên Live song song, mỗi phiên tự xoay mỗi 8:30. Suy từ 2.3:

| | Gửi lên | Tải xuống |
|---|---|---|
| Chiều 1, mật độ nói ~50% | ~55 MB/giờ | ~172 MB/giờ |
| Chiều 2, push-to-talk | thấp hơn nhiều, theo thời gian giữ phím | ~172 MB/giờ (phiên giữ ấm) |

Chiều tải xuống **không lọc được** và không phụ thuộc push-to-talk: model stream audio suốt phiên
kể cả khi không nhận gì. Tổng ~344 MB/giờ tải xuống là cái giá của việc giữ hai phiên ấm.

### 10.4 Rủi ro riêng của chiều 2

1. **Người dùng câm nếu chiều 2 chết** — giảm nhẹ bằng bypass (10.2.3), nhưng bypass phải được
   kiểm bằng tay trước mỗi buổi quan trọng, không thể chỉ tin là nó chạy.
2. **Độ trễ đổi lượt.** Người nghe nhận tiếng Anh chậm 1–2s so với lúc người dùng nói xong. Đây
   là bản chất của phiên dịch, không sửa được bằng kỹ thuật; nhưng nó đổi cách hội thoại diễn ra
   và cần nói trước với người trong họp.
3. **Ngưỡng micro chưa đo.** Mọi phép đo trong tài liệu này dùng TTS nội bộ trên VB-CABLE. Chưa
   có số nào từ micro thật trong phòng thật.
