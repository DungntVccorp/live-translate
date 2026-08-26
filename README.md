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

## Phát triển

```bash
dotnet test                                                  # chạy toàn bộ test
dotnet publish src/VirtualMicTts -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -o publish  # build ra 1 file .exe
```

Thiết kế: `docs/superpowers/specs/2026-08-18-virtual-mic-tts-design.md`
