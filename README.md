# Virtual Mic TTS & LiveTranslate

Hai app khay hệ thống cho Windows, dùng chung micro ảo VB-CABLE để chen vào âm thanh của app họp
(Zoom, Teams, Meet…):

| App | Làm gì |
|---|---|
| **VirtualMicTts** | Đọc to đoạn text vừa sao chép vào micro ảo — người bên kia nghe giọng đọc thay vì micro thật |
| **LiveTranslate** | Dịch trực tiếp bằng Gemini Live. **Chiều nghe:** tiếng họp → tiếng Việt vào tai nghe. **Chiều nói:** giọng bạn → tiếng Nhật vào micro của app họp |

Mỗi app đọc `settings.json` nằm cạnh file `.exe` của nó, và đều có menu "Tải lại cấu hình".

**Hai app không chạy cùng lúc được:** chiều nghe của LiveTranslate bắt loopback `CABLE Input`,
đúng đường mà VirtualMicTts đổ giọng đọc vào — giọng đọc sẽ bị dịch rồi phát vào tai bạn.

---

## VirtualMicTts — micro ảo đọc text

Sao chép một đoạn văn bản, bấm phím tắt, và tool lắng nghe bên ngoài (Zoom, Discord, phần mềm
nhận dạng giọng nói…) sẽ nghe thấy giọng đọc đoạn đó thay vì tiếng micro thật.

### Cách hoạt động

Âm thanh TTS được đổ vào `CABLE Input` — một thiết bị phát ảo do VB-CABLE tạo ra. Tool
lắng nghe chọn `CABLE Output` làm micro. Đây là một đường riêng, cách ly hoàn toàn với
card sound thật, nên không lẫn nhạc, tiếng thông báo, hay tiếng người khác trong cuộc họp.

Song song với đó, app tự gửi `Right Alt` để bật tool trước khi đọc và tắt nó sau khi đọc
xong.

**Giới hạn cần biết:** việc tự tắt tool khi thoát chỉ chạy khi app thoát bình thường (menu
"Thoát", hoặc đóng qua các đường thông thường khác). Nếu tiến trình bị buộc dừng đột ngột —
Task Manager "End task", mất điện, hay runtime .NET tự sập — Windows không cho code dọn dẹp
chạy nữa, nên tool lắng nghe có thể vẫn đang BẬT sau đó. Gặp trường hợp này, hãy tự bấm
`Right Alt` một lần để tắt tool.

Mặc định app **không** phát lại giọng đọc qua loa/tai nghe của chính máy bạn — chỉ tool
lắng nghe (qua `CABLE Output`) nhận được. Lý do: nếu bật nghe lại sẵn mà thiết bị phát ra
lại là loa ngoài, micro thật của bạn sẽ bắt lại chính tiếng đọc đó và cả phòng sẽ nghe
thấy. Muốn tự nghe lại qua tai nghe của mình, tick "Nghe lại qua tai nghe" trong menu khay
hệ thống — có thể bật/tắt bất cứ lúc nào, không ảnh hưởng tới những gì tool lắng nghe nhận
được.

### Yêu cầu

- Windows 10/11 x64
- [VB-CABLE](https://vb-audio.com/Cable/) — cài bằng quyền Administrator, khởi động lại máy
- Ít nhất một giọng TTS en-US (Windows có sẵn Microsoft David và Microsoft Zira)

### Cài đặt

1. Cài VB-CABLE, khởi động lại máy
2. Chạy `VirtualMicTts.exe` — app nằm ở khay hệ thống
3. Trong tool lắng nghe, chọn micro là `CABLE Output`
4. Sao chép một đoạn text, bấm `Ctrl+Alt+S`

### Cấu hình

Sửa `settings.json` nằm cạnh file `.exe`, rồi dùng menu khay → "Tải lại cấu hình". Việc
tải lại áp dụng cấu hình mới ngay lập tức — không cần khởi động lại app — bao gồm cả giọng
đọc, tốc độ, và phím tắt; nếu đang đọc dở hoặc cấu hình mới có lỗi, app sẽ từ chối tải lại
và giữ nguyên cấu hình đang chạy.

Các giá trị hay phải tinh chỉnh:

- `remoteHotkey.preDelayMs` — tăng lên nếu tool bị mất chữ đầu câu
- `remoteHotkey.postDelayMs` — tăng lên nếu tool bị mất chữ cuối câu
- `remoteHotkey.postReleaseDelayMs` — khoảng lắng sau khi bạn thả phím tắt, trước khi gửi phím ra
  ngoài (mặc định 400). Tăng lên nếu tool không nhận lần gửi đầu: nhiều công cụ bỏ qua trigger
  đến quá gần sự kiện bàn phím trước đó. So chiếu bằng menu "Kiểm tra phím tắt" — menu chạy được
  mà phím tắt không chạy thì đây là núm cần tăng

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

---

## LiveTranslate — dịch trực tiếp cuộc họp

Hai chiều độc lập, bật/tắt riêng trong cùng một app khay:

- **Chiều nghe:** bắt tiếng app họp phát ra, gửi lên Gemini Live, phát bản dịch tiếng Việt vào
  tai nghe. Transcript gốc và bản dịch ghi ra log.
- **Chiều nói:** giữ phím để nói vào mic thật, bản dịch tiếng Nhật được bơm vào micro ảo mà app
  họp nghe.

Trễ từ lúc có transcript gốc đến lúc có bản dịch đo được khoảng 0,14–0,35 giây.

### Yêu cầu

- Windows 10/11 x64, [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)
  (bản build trong repo là framework-dependent)
- [VB-CABLE](https://vb-audio.com/Cable/) — cho chiều nghe
- [VB-Audio Hi-Fi Cable](https://vb-audio.com/Cable/) — chỉ cần cho chiều nói (donationware,
  miễn phí như VB-CABLE)
- Gemini API key — lấy tại https://aistudio.google.com/apikey
- **Tai nghe**, không dùng loa ngoài: bản dịch phát ra loa sẽ lọt vào mic thật

### Định tuyến

```
App họp loa ra ─▶ CABLE Input ─loopback─▶ [nghe] ─▶ Gemini(vi) ─▶ Headphones
Micro thật ──────────capture───────────▶ [nói]  ─▶ Gemini(ja) ─▶ Hi-Fi Cable Input
                                 App họp mic ◀── Hi-Fi Cable Output ◀──┘
```

Trong app họp: **loa = `CABLE Input`**, **mic = `Hi-Fi Cable Output`** (chỉ khi dùng chiều nói;
không thì giữ mic thật).

### Cài đặt nhanh (chiều nghe)

1. Cài VB-CABLE, khởi động lại máy
2. Mở `settings.json` cạnh `LiveTranslate.exe`, điền `apiKey`
3. Chạy `LiveTranslate.exe` — app nằm ở khay hệ thống
4. Trong app họp, chọn loa là `CABLE Input`
5. Menu khay → "Phát ra" → chọn tai nghe của bạn
6. Menu khay → "Bật dịch nghe"

### Cấu hình chiều nghe

`settings.json` cho phép comment `//` và dấu phẩy thừa. Sửa xong dùng menu "Tải lại cấu hình".

| Khoá | Mặc định | Ghi chú |
|---|---|---|
| `apiKey` | `""` | bắt buộc khi bật dịch; không bao giờ ghi ra log |
| `model` | `models/gemini-3.5-live-translate-preview` | model duy nhất hỗ trợ `translationConfig`. Bản preview, Google đổi tên thì sửa dòng này, không cần build lại |
| `targetLanguageCode` | `vi` | mã BCP-47 của ngôn ngữ đích |
| `echoTargetLanguage` | `true` | người nói đã dùng sẵn tiếng đích thì model nhại lại nguyên văn thay vì im lặng — hợp với họp lẫn Việt–Anh |
| `capture.deviceMatch` | `CABLE Input (VB-Audio Virtual Cable)` | thiết bị **phát** để bắt loopback |
| `output.deviceMatch` | `Headphones` | nơi phát bản dịch; phải khác `capture` |
| `gate.threshold` | `0.005` | biên độ đỉnh dưới ngưỡng này coi là im lặng, không gửi lên. Tăng nếu tiếng ồn nền bị gửi; giảm nếu mất đầu câu nói nhỏ |
| `gate.hangoverMs` | `600` | giữ cổng mở thêm sau khi hết tiếng để không cắt đuôi từ |
| `session.rotateAfterSeconds` | `510` | chủ động xoay phiên trước khi server cắt ở giây ~540; phải `< 540` |

**`deviceMatch` khớp theo chuỗi con, không phân biệt hoa thường, lấy thiết bị đầu tiên.** Vì
thế nên ghi tên đầy đủ — chọn thiết bị trong menu khay sẽ tự ghi tên đầy đủ. App từ chối cấu
hình khi hai deviceMatch có thể trỏ cùng một thiết bị (chuỗi này chứa chuỗi kia), vì bản dịch
sẽ bị bắt lại rồi dịch tiếp thành vòng lặp.

### Chiều nói (mic → tiếng Nhật)

**Không dùng `CABLE In 16ch`** làm đường ra: đó là cửa phát thứ hai của CHÍNH sợi VB-CABLE gốc,
trộn chung vào `CABLE Output` — tiếng họp sẽ lọt ngược vào mic.

**`capture.deviceMatch` của chiều nghe phải là tên đầy đủ** `CABLE Input (VB-Audio Virtual Cable)`.
`"CABLE Input"` trần cũng khớp `Hi-Fi Cable Input (...)` — app sẽ từ chối cấu hình vì chiều nghe
có thể bắt nhầm đúng cửa đang nhận tiếng Nhật.

Bật bằng cách thêm mục `speak` vào `settings.json` (hoặc chọn mic trong menu khay → "Mic",
app tự tạo mục này):

```jsonc
"speak": {
  "targetLanguageCode": "ja",
  "capture": { "deviceMatch": "Microphone (AB13X" },   // mic thật — bắt buộc, không có mặc định
  "output":  { "deviceMatch": "Hi-Fi Cable Input (VB-Audio Hi-Fi Cable)" },   // cửa PHÁT, không phải Output
  "pushToTalk": { "key": "F8", "tailMs": 300 }
}
```

| Khoá trong `speak` | Mặc định | Ghi chú |
|---|---|---|
| `targetLanguageCode` | `ja` | |
| `echoTargetLanguage` | `true` | |
| `capture.deviceMatch` | — | **bắt buộc**: tên mic khác nhau trên mỗi máy |
| `output.deviceMatch` | `Hi-Fi Cable Input (VB-Audio Hi-Fi Cable)` | không được trùng `capture.deviceMatch` của chiều nghe |
| `pushToTalk.key` | `F8` | MỘT phím đơn theo tên trong `System.Windows.Forms.Keys`; không nhận tổ hợp Ctrl/Shift/Alt |
| `pushToTalk.tailMs` | `300` | gửi thêm sau khi nhả phím; tăng nếu mất chữ cuối câu |
| `gate.threshold` / `gate.hangoverMs` | `0` / `0` | push-to-talk đã thay vai trò cổng |

- **Giữ phím để nói**, nhả ra là câu được dịch nốt. Không giữ thì không gửi gì.
- **Phím KHÔNG bị nuốt**: nó vẫn tới app đang focus. Chọn phím app họp không dùng.
- **Chiều nói dừng = bạn bị câm trong cuộc họp**: app họp chỉ nghe `Hi-Fi Cable Output`. Khi app báo
  "Dịch nói đã dừng", đổi mic của app họp về mic thật. Trước buổi quan trọng hãy biết sẵn cách đổi.

### Menu khay

| Mục | Tác dụng |
|---|---|
| Bật/Tắt dịch nghe | |
| Bắt từ | chọn thiết bị phát để bắt loopback (`capture.deviceMatch`) |
| Phát ra | chọn nơi phát bản dịch (`output.deviceMatch`) |
| Bật/Tắt dịch nói | cần có mục `speak` |
| Mic | chọn mic thật (`speak.capture.deviceMatch`) — tạo mục `speak` nếu chưa có |
| Phát vào | chọn micro ảo nhận tiếng Nhật (`speak.output.deviceMatch`) |
| Kiểm tra thiết bị | đo xem `capture.deviceMatch` có thực sự có tiếng không (tắt dịch nghe trước) |
| Mở thư mục log | |
| Tải lại cấu hình | |

Chọn thiết bị trong menu sẽ ghi thẳng vào `settings.json`, sau khi kiểm tra hợp lệ. Danh sách
thiết bị được dựng lại mỗi lần mở menu, nên cắm tai nghe giữa chừng vẫn thấy.

Mọi lỗi làm dừng dịch đều hiện **hộp thoại**, không chỉ đổi tooltip.

### Chẩn đoán

- **Log:** thư mục `logs` cạnh exe, mỗi lần bật một file `yyyy-MM-dd_HHmmss_nghe.log` hoặc `…_noi.log`, ghi
  transcript gốc và bản dịch.
- **Đo thiết bị bằng dòng lệnh** (không hiện hộp thoại, ghi kết quả ra `probe-result.txt` cạnh exe):

  ```powershell
  .\LiveTranslate.exe --probe "CABLE Input (VB-Audio Virtual Cable)" 12
  ```

  Tham số: chuỗi deviceMatch (mặc định `CABLE Input`) và số giây đo (mặc định 12). Phát thử
  âm thanh vào thiết bị trong lúc đo; biên độ đỉnh bằng 0 nghĩa là không có gì chảy qua. Không
  tìm thấy thiết bị thì file kết quả liệt kê các thiết bị đang có.

### Băng thông

| | Tải lên | Tải xuống |
|---|---|---|
| Chiều nghe, họp nói ~50% thời gian | ~55 MB/giờ (~115 MB/giờ nếu không có cổng im lặng) | ~172 MB/giờ |
| Chiều nói, push-to-talk | theo thời gian giữ phím | ~172 MB/giờ |

Chiều tải xuống chạy liên tục kể cả khi không ai nói: đó là giá của việc giữ phiên ấm để không
trễ lúc bắt đầu câu. Bật cả hai chiều là ~344 MB/giờ tải xuống — đáng để ý khi dùng 4G.

### Xử lý lỗi và giới hạn

- **Mất kết nối:** tự nối lại với backoff 1-2-4-8 giây (khoảng 15 giây); quá 5 lần liên tiếp
  thì dừng và báo.
- **`1011 Resource exhausted`** (hết quota): dừng hẳn, không thử lại.
- **Thiết bị âm thanh bị rút giữa chừng:** dừng và báo; cắm lại rồi bật lại.
- **Không thấy thiết bị:** thông báo kèm danh sách thiết bị đang có.
- Không chạy cùng lúc với VirtualMicTts (xem đầu trang).

### Bảo mật apiKey

`apiKey` chỉ nằm trong `settings.json` cạnh exe; app không ghi nó ra log, hộp thoại hay thông
báo lỗi. Đừng commit file `settings.json` đã điền key — thư mục `publish/` đã nằm trong
`.gitignore`.

---

## LiveTranslate bản Rust (đang thử, `rust/`)

Bản viết lại bằng Rust, giao diện là một cửa sổ (iced) thay cho menu khay. Lõi giữ đúng hành vi
bản C# ở trên; `settings.json` của bản C# dùng lại được nguyên văn. Bản C# vẫn giữ cho tới khi bản
Rust qua đủ checklist tay.

```bash
cargo test  --manifest-path rust/Cargo.toml                  # toàn bộ test
cargo build --manifest-path rust/Cargo.toml --release -p lt-app
# → rust/target/release/live-translate.exe: MỘT file, không cần cài .NET
```

Chép `live-translate.exe` và `settings.json` vào cùng một thư mục rồi chạy. Không có `settings.json`
thì app tự tạo bản mặc định. `--probe [match] [giây]` giữ nguyên như bản C#.

Khác với bản C#:

- **Cửa sổ thay menu khay.** Mỗi chiều một thẻ: nút Bật/Tắt, trạng thái, chọn thiết bị (danh sách
  đọc lại mỗi lần mở). Transcript gốc/dịch xem ngay trong cửa sổ (mục "▸ Transcript"); file log
  vẫn ghi đủ. Đóng cửa sổ là thoát; icon khay sẽ làm sau.
- **Lỗi hiện thành dải đỏ trong thẻ** và cửa sổ tự nổi lên, thay cho hộp thoại.
- **⚙ Cài đặt** sửa được apiKey, model, ngôn ngữ, cổng im lặng, xoay phiên, phím push-to-talk. Lưu
  chỉ ghi những ô bạn đã đổi, nạp thử trước khi ghi; comment trong file sẽ mất khi lưu (như bản C#).
- **Không còn "Tải lại cấu hình":** app đọc lại `settings.json` mỗi lần bấm Bật và mỗi lần mở Cài
  đặt — sửa tay file rồi bấm Bật là ăn ngay.
- **Không còn trễ 1 giây của resampler** ở chiều nói: Windows tự đổi định dạng/tần số mẫu.
- Log có thêm dòng `gửi lên N B/s` mỗi 60 giây để soát băng thông.

Công cụ phát triển (không ship): `cargo run --manifest-path rust/Cargo.toml -p lt-cli -- devices |
probe | selftest | play | listen | speak`. Kết quả chạy thật ghi ở
`docs/superpowers/specs/2026-12-15-live-translate-rust-run.txt`.

---

## Phát triển

```
src/
  VirtualMicTts/          app khay đọc text
  VirtualMicTts.Audio/    dùng chung: tìm thiết bị theo deviceMatch, chuyển định dạng âm thanh
  LiveTranslate/          app khay dịch trực tiếp
tests/                    xUnit
docs/superpowers/specs/   tài liệu thiết kế
```

```bash
dotnet test                                                  # chạy toàn bộ test

# VirtualMicTts: 1 file .exe tự chứa runtime
dotnet publish src/VirtualMicTts -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish

# LiveTranslate: framework-dependent, cần .NET 8 Desktop Runtime trên máy chạy
dotnet publish src/LiveTranslate -c Release -o publish/LiveTranslate
```

Thiết kế:

- `docs/superpowers/specs/2026-08-18-virtual-mic-tts-design.md` — VirtualMicTts
- `docs/superpowers/specs/2026-08-27-mixed-language-tts-design.md` — đọc lẫn Việt/Anh
- `docs/superpowers/specs/2026-09-11-live-translate-design.md` — LiveTranslate chiều nghe
- `docs/superpowers/specs/2026-10-12-live-translate-speak-design.md` — LiveTranslate chiều nói
- `docs/superpowers/specs/2026-12-15-live-translate-rust-design.md` — LiveTranslate bản Rust + iced
