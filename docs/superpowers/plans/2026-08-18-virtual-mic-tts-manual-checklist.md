# Checklist kiểm tra thủ công — Virtual Mic TTS

Chạy sau khi `dotnet test` xanh và đã cài VB-CABLE.

## Chuẩn bị

- [ ] `CABLE Input` và `CABLE Output` xuất hiện trong Sound Control Panel
- [ ] Mở tool lắng nghe, đặt micro của nó là `CABLE Output`
- [ ] Tool lắng nghe đang dùng Right Alt làm phím bật/tắt
- [ ] Chạy `publish/VirtualMicTts.exe`, thấy icon xanh ở khay hệ thống

## Chức năng chính

- [ ] Sao chép một câu tiếng Anh, bấm `Ctrl+Alt+S` → tool nhận đúng nội dung
- [ ] Icon khay chuyển đỏ trong lúc đọc, trở lại xanh khi xong
- [ ] Tool lắng nghe tự tắt sau khi đọc xong (BB-1)
- [ ] Với cấu hình mặc định (nghe lại đang TẮT), loa/tai nghe của máy im lặng trong lúc đọc,
      nhưng tool lắng nghe vẫn nhận đúng nội dung — không ai trong phòng nghe thấy giọng đọc

## Nghe lại qua tai nghe (mặc định TẮT)

`AppSettings.Defaults` đặt `output.monitor.enabled = false`. Lý do: nếu bật sẵn với
`deviceMatch` rỗng, mọi câu đọc cũng phát ra thiết bị phát mặc định của Windows — nếu đó là
loa ngoài, micro thật của bạn sẽ bắt lại tiếng đọc và cả phòng nghe thấy.

- [ ] Ngay sau khi cài đặt, mục "Nghe lại qua tai nghe" trong tray menu KHÔNG được tick sẵn
- [ ] Tick "Nghe lại qua tai nghe" → giọng đọc phát ra nghe được qua tai nghe/loa
- [ ] Bỏ tick lại → tai nghe/loa im lặng trở lại, tool lắng nghe vẫn nhận đúng nội dung như cũ

## Tải lại cấu hình thực sự áp dụng

- [ ] Sửa `tts.voice` trong `settings.json` sang một giọng khác đang có trên máy, bấm
      "Tải lại cấu hình" → câu đọc tiếp theo dùng giọng mới, và dấu tick trong menu Giọng
      chuyển sang đúng giọng đó
- [ ] Sửa `triggerHotkey` sang một tổ hợp còn trống, bấm "Tải lại cấu hình" → tổ hợp mới
      bấm được, tổ hợp cũ không còn tác dụng nữa
- [ ] Đặt `triggerHotkey` và `remoteHotkey.keys` trùng nhau, bấm "Tải lại cấu hình" → app từ
      chối, balloon báo lỗi, app vẫn tiếp tục chạy với cấu hình cũ (không crash, không áp
      dụng cấu hình hỏng)
- [ ] Bấm "Tải lại cấu hình" khi không sửa gì trong `settings.json` → không có balloon lỗi
      nào xuất hiện, các dấu tick trong tray giữ nguyên

## Khôi phục sau xung đột hotkey

- [ ] Đặt `triggerHotkey` trùng với hotkey của một ứng dụng khác đang chạy (ứng dụng đó chỉ
      giữ tổ hợp mới, không giữ tổ hợp cũ), bấm "Tải lại cấu hình" → balloon báo tổ hợp mới
      bị từ chối và tổ hợp cũ vẫn đang hoạt động; xác nhận tổ hợp cũ vẫn bấm được
- [ ] Đặt `triggerHotkey` sao cho ứng dụng khác giữ cả tổ hợp mới lẫn tổ hợp cũ, bấm
      "Tải lại cấu hình" → balloon báo hiện KHÔNG có hotkey nào đang hoạt động; sau đó đóng
      ứng dụng gây xung đột, bấm "Tải lại cấu hình" lần nữa → hotkey hoạt động trở lại mà
      KHÔNG cần khởi động lại app

## Tải lại cấu hình trong lúc đang đọc

- [ ] Bắt đầu đọc một đoạn dài, bấm "Tải lại cấu hình" giữa lúc đang đọc → app từ chối,
      balloon nhắc chờ đọc xong rồi hãy tải lại; câu đang đọc dở không bị ảnh hưởng

## Menu Giọng/Tốc độ khi đang đọc

- [ ] Trong lúc đang đọc, hai menu con "Giọng" và "Tốc độ" bị xám đi (disabled)
- [ ] Ngay khi đọc xong, cả hai menu con bật lại bình thường
- [ ] Sau khi phanh khẩn cấp giữa chừng, hoặc sau một lần đọc lỗi (ví dụ mất thiết bị phát),
      hai menu con cũng bật lại bình thường — không bị kẹt ở trạng thái xám

## Cảnh báo lúc khởi động

- [ ] Đặt `tts.voice` thành một tên giọng không tồn tại trên máy, mở app → app vẫn khởi động
      được, balloon cảnh báo đã dùng giọng thay thế, và vẫn đọc được bình thường

## Rò rỉ handle thiết bị khi khởi động (khó quan sát trực tiếp)

- [ ] Mở app với `CABLE Input` đang có mặt → không xuất hiện balloon lỗi/cảnh báo nào cho
      bước kiểm tra thiết bị lúc khởi động
- [ ] Khởi động lại app nhiều lần liên tiếp, theo dõi bằng Process Explorer
      (View → Lower Pane View → Handles) → không thấy handle COM audio (`MMDevice`) tích lũy
      thêm sau mỗi lần khởi động

## Phanh khẩn cấp

- [ ] Sao chép một đoạn dài, bấm `Ctrl+Alt+S`, rồi bấm lại giữa lúc đang đọc
      → dừng ngay và tool tắt (BB-1)

## Cảnh báo trước khi chạy (đọc trước khi test)

- [ ] **Bố cục bàn phím có phím AltGr:** nếu bố cục hiện tại của bạn (vd US-International,
      nhiều bố cục châu Âu) định nghĩa AltGr, `KeyboardLayoutProbe.CurrentLayoutHasAltGr()`
      trả về `true`. Trên những bố cục này Right Alt có thể bị trình khác diễn dịch khác —
      tool lắng nghe phải được cấu hình để chấp nhận chính tổ hợp này (Right Alt đơn thuần),
      nếu không phím tắt tắt/bật sẽ không hoạt động. Nếu bạn dùng một trong các bố cục đó,
      hãy đảm bảo tool lắng nghe đang dùng Right Alt chứ không phải Left Alt hay một tổ hợp khác.

- [ ] **UIPI / quyền gửi phím tắt liên tiến trình:** nếu `VirtualMicTts.exe` chạy ở mức
      truy cập (integrity level) thấp hơn tool lắng nghe (ví dụ bạn chạy tool lắng nghe
      với "Run as administrator" còn app chạy bình thường), Windows sẽ **chặn** SendInput
      gửi Right Alt vào tool kia — app sẽ báo "Gửi phím tắt bị chặn" qua balloon. Nếu
      gặp cảnh báo này, chạy `VirtualMicTts.exe` ở cùng mức với tool lắng nghe (cả hai
      bình thường, hoặc cả hai "as administrator") rồi bấm "Tải lại cấu hình".

- [ ] **Khởi động bùng balloon (Windows throttling):** lúc khởi động, NotifyIcon có thể
      bắn một vài balloon liên tiếp (vd "giọng thay thế" + "đã sẵn sàng"). Windows chỉ hiện
      balloon đầu tiên rồi lặng lẽ bỏ qua phần còn lại trong vài giây — đây là hành vi
      của hệ thống, không phải lỗi app. Nếu cần xem tất cả, mở Action Center.


## Đọc văn bản lẫn tiếng Việt và tiếng Anh

- [ ] Menu tray có mục "Tự chọn giọng theo ngôn ngữ" và mặc định ĐANG được tick
- [ ] Menu "Giọng" liệt kê nhiều hơn 12 giọng, và có `Microsoft An (vi-VN)`
- [ ] Sao chép "Tôi cần deploy cái service này lên production trước sprint review." rồi bấm
      `Ctrl+Alt+S` → giọng Việt đọc, và Typeless ra đúng cả phần tiếng Việt lẫn năm từ tiếng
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

## Tinh chỉnh độ trễ

- [ ] Nếu tool bị mất chữ đầu câu → tăng `preDelayMs`
- [ ] Nếu tool bị mất chữ cuối câu → tăng `postDelayMs`
- [ ] Nếu tool KHÔNG nhận lần gửi đầu (bật muộn, hoặc chỉ bật sau khi đọc xong) → tăng
      `postReleaseDelayMs`. Dùng menu "Kiểm tra phím tắt" làm bản so chiếu: menu đó gửi phím khi
      không có phím nào đang giữ, nên nếu menu chạy đúng mà phím tắt không, nguyên nhân là
      khoảng lắng còn quá ngắn
- [ ] Sau khi sửa settings.json, dùng menu "Tải lại cấu hình" và thử lại

## Các trường hợp biên

- [ ] Clipboard rỗng, bấm `Ctrl+Alt+S` → balloon nhắc, tool KHÔNG bật (BB-3)
- [ ] Sao chép một đoạn dài hơn 2000 ký tự → balloon báo đã cắt, vẫn đọc phần đã cắt
- [ ] Bỏ tick "Gửi phím tắt ra ngoài" → vẫn phát âm nhưng tool không tự bật
- [ ] Tắt VB-CABLE trong Device Manager, bấm `Ctrl+Alt+S`
      → balloon báo lỗi, KHÔNG có tiếng nào phát ra loa (BB-2)
- [ ] Bật lại VB-CABLE, dùng "Tải lại cấu hình" → hoạt động lại bình thường
- [ ] Rút thiết bị USB audio rồi cắm lại → app vẫn tìm đúng `CABLE Input`
- [ ] Đặt `triggerHotkey` và `remoteHotkey.keys` trùng nhau, mở app
      → hộp thoại từ chối khởi động (BB-4)
- [ ] Chọn "Thoát" trong tray menu giữa lúc đang đọc → tool lắng nghe được tắt trước khi app
      thoát (BB-1, qua `Application.ApplicationExit`)

  > **Giới hạn đã biết, không phải một bước kiểm tra:** nếu tiến trình bị buộc dừng đột ngột
  > (Task Manager "End task" trên tiến trình không có cửa sổ chính gọi thẳng
  > `TerminateProcess`, mất điện, hoặc runtime .NET tự sập), Windows không chạy
  > `AppDomain.ProcessExit`/`Application.ApplicationExit` — `EmergencyRelease` không kịp gửi
  > phím tắt và tool lắng nghe có thể vẫn đang BẬT. Đây là giới hạn thật của BB-1, không phải
  > lỗi có thể sửa trong user-mode (một tiến trình bị kill cứng thì không còn cơ hội chạy thêm
  > code). Nếu gặp trường hợp này, tự bấm Right Alt một lần để tắt tool.

- [ ] Làm hỏng cú pháp settings.json, mở app → balloon **cảnh báo** (không phải lỗi) báo sai cú
      pháp, app vẫn khởi động và chạy tiếp bình thường với cấu hình mặc định
