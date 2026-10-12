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

Sửa `settings.json` nằm cạnh file `.exe`, rồi dùng menu khay → "Tải lại cấu hình". Việc
tải lại áp dụng cấu hình mới ngay lập tức — không cần khởi động lại app — bao gồm cả giọng
đọc, tốc độ, và phím tắt; nếu đang đọc dở hoặc cấu hình mới có lỗi, app sẽ từ chối tải lại
và giữ nguyên cấu hình đang chạy.

Hai giá trị hay phải tinh chỉnh:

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

## LiveTranslate — chiều nói (mic → tiếng Nhật)

Chiều nói dịch tiếng của bạn từ mic thật sang tiếng Nhật rồi bơm vào micro ảo mà app họp nghe.
Chạy song song với chiều nghe, trong cùng một app khay.

**Cần cài thêm [VB-Audio Hi-Fi Cable](https://vb-audio.com/Cable/)** (donationware, miễn phí
như VB-CABLE; sợi VB-CABLE gốc đã dành cho chiều nghe). Định tuyến:

```
App họp loa ra ─▶ CABLE Input ─loopback─▶ [nghe] ─▶ Gemini(vi) ─▶ Headphones
Micro thật ──────────capture───────────▶ [nói]  ─▶ Gemini(ja) ─▶ Hi-Fi Cable Input
                                 App họp mic ◀── Hi-Fi Cable Output ◀──┘
```

Trong app họp: loa = `CABLE Input`, mic = `Hi-Fi Cable Output`.

**Không dùng `CABLE In 16ch`**: đó là cửa phát thứ hai của CHÍNH sợi VB-CABLE gốc, trộn chung vào
`CABLE Output` — tiếng họp sẽ lọt ngược vào mic.

**`capture.deviceMatch` của chiều nghe phải là tên đầy đủ** `CABLE Input (VB-Audio Virtual Cable)`.
deviceMatch khớp theo chuỗi con, và `"CABLE Input"` trần cũng khớp `Hi-Fi Cable Input (...)` — app
sẽ từ chối cấu hình vì chiều nghe có thể bắt nhầm đúng cửa đang nhận tiếng Nhật.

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

- **Giữ phím để nói** (mặc định `F8`), nhả ra là câu được dịch nốt. Không giữ thì không gửi gì.
- **Phím KHÔNG bị nuốt**: nó vẫn tới app đang focus. Chọn phím app họp không dùng.
- `pushToTalk.tailMs` — tăng lên nếu mất chữ cuối câu khi nhả phím sớm.
- **Chiều nói dừng = bạn bị câm trong cuộc họp**: app họp chỉ nghe `Hi-Fi Cable Output`. Khi app báo
  "Dịch nói đã dừng", đổi mic của app họp về mic thật. Trước buổi quan trọng hãy biết sẵn cách đổi.
- Phiên chiều nói giữ ấm suốt lúc bật: ~172 MB/giờ tải xuống kể cả khi không nói.
- Transcript ghi ở thư mục `logs`, file `…_nghe.log` và `…_noi.log`.

## Phát triển

```bash
dotnet test                                                  # chạy toàn bộ test
dotnet publish src/VirtualMicTts -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -o publish  # build ra 1 file .exe
```

Thiết kế: `docs/superpowers/specs/2026-08-18-virtual-mic-tts-design.md`
