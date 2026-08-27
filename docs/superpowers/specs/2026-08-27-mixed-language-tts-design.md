# Thiết kế: đọc văn bản lẫn tiếng Việt và tiếng Anh

Ngày: 2026-08-27
Trạng thái: cửa spike (mục 9) ĐÃ ĐẠT 2026-08-27 — sẵn sàng lập kế hoạch thực thi
Bổ sung cho: `2026-08-18-virtual-mic-tts-design.md` — thay thế mục §3.4 của tài liệu đó

## 1. Bối cảnh và mục tiêu

Người dùng có nhiều văn bản lẫn tiếng Việt và tiếng Anh **trong cùng một câu**, kiểu
"Tôi cần deploy cái service này lên production trước sprint review". Hiện app chỉ đọc được
en-US, nên phần tiếng Việt ra cháo chữ.

### Mục tiêu

- Đọc được văn bản lẫn Việt–Anh bằng một giọng phù hợp, offline, miễn phí.
- Tự chọn ngôn ngữ chủ đạo, người dùng không phải đổi giọng bằng tay mỗi lần.
- Không thay đổi bất kỳ bất biến an toàn nào đang có (BB-1 đến BB-4).

### Ngoài phạm vi

- Tách câu theo từ rồi đổi giọng giữa câu. Xem mục 3.2 về lý do.
- Tiếng Nhật. Máy đã có `Microsoft Haruka Desktop` (ja-JP) nên mở rộng sau này là thêm một
  nhánh trong bộ nhận dạng, không phải thiết kế lại.
- Nhận dạng tiếng Việt **viết không dấu**. Xem mục 3.3 về giới hạn đã biết này.

## 2. Khảo sát môi trường — số liệu thật trên máy đích

Đo ngày 2026-08-27 trên Windows 11 Pro 10.0.26200.

| Nguồn | Số giọng | Có vi-VN? |
|---|---|---|
| `System.Speech.GetInstalledVoices()` | 12 giọng / 11 ngôn ngữ | Không |
| `HKLM\SOFTWARE\Microsoft\Speech\Voices\Tokens` | 12 | Không |
| `HKLM\SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens` | 31 | Không |
| `Get-WindowsCapability` lọc `TextToSpeech` | 13 `Installed`, phần còn lại `NotPresent` | **Có, `NotPresent`** |

Kết luận quan trọng nhất nằm ở phép đối chiếu: **13 ngôn ngữ ở trạng thái `Installed`, nhưng
`System.Speech` chỉ thấy 11.** Hai cái thiếu là `nl-NL` và `pt-PT` — đúng hai gói được cài
thêm về sau chứ không đi kèm ảnh gốc Windows. Trong OneCore chúng có mặt
(`MSTTS_V110_nlNL_Frank`, `MSTTS_V110_ptPT_Helia`), trong SAPI thì không.

Đây là thí nghiệm tự nhiên sẵn có trên máy, và nó cho biết chắc chắn điều gì sẽ xảy ra với
`vi-VN`: gói TTS cài thêm **chỉ đăng ký vào OneCore**, và `System.Speech` không thấy chúng.

### Xác nhận sau khi cài gói vi-VN (2026-08-27)

Dự đoán trên đã được kiểm chứng trực tiếp bằng script spike:

- `Add-WindowsCapability -Online -Name "Language.TextToSpeech~~~vi-VN~0.0.1.0"` thành công.
  Sinh ra token `MSTTS_V110_viVN_An`, `Name` = `Microsoft An`, LCID `42A`.
- **WinRT `SpeechSynthesizer.AllVoices` thấy 31 giọng, gồm `vi-VN Microsoft An`.**
  `System.Speech` vẫn chỉ thấy 12. Đúng như dự đoán — chỉ WinRT dùng được giọng này.
- WinRT trả WAV **16 bit PCM 16000 Hz mono** (9,8 giây cho câu mẫu 137 ký tự).
- Mix format thật của `CABLE Input (VB-Audio Virtual Cable)`: **48000 Hz stereo 32-bit float**.
  Chuỗi resample 16 kHz mono → 48 kHz stereo float chạy thông qua `MediaFoundationResampler`.
- TFM `net8.0-windows10.0.19041.0` + WinRT + NAudio 2.2.1 biên dịch không cảnh báo, không xung đột.

Tức là toàn bộ phần kỹ thuật của mục 3.1 đã được chứng minh trước khi viết code sản phẩm.
Chất lượng phiên âm của Typeless — giả định trung tâm còn lại — cũng đã xác nhận đạt, xem mục 9.

## 3. Quyết định kiến trúc

### 3.1 WinRT `Windows.Media.SpeechSynthesis` thay cho `System.Speech`

Thay thế quyết định §3.4 của thiết kế gốc. Tài liệu đó chọn SAPI5 và ghi rõ đánh đổi
"không truy cập được giọng Mark của OneCore — chấp nhận được", đồng thời để `ITtsEngine`
làm chỗ thay engine về sau. Giờ là lúc dùng chỗ đó: đánh đổi ấy đã chuyển từ "mất một giọng
tiếng Anh không cần thiết" thành "không đọc được tiếng Việt", nên không còn chấp nhận được.

WinRT là API duy nhất thấy giọng OneCore. Kéo theo:

- TFM `net8.0-windows` → `net8.0-windows10.0.19041.0`.
- `SpeechSynthesizer.SynthesizeTextToStreamAsync` trả stream WAV → phải đọc header lấy đúng
  định dạng thay vì giả định 16 kHz mono. `AudioRouter` đã tự resample về mix format của
  thiết bị nên tầng dưới không đổi.
- Thang tốc độ: `-10..10` (hợp đồng `ITtsEngine.SetRate`, giữ nguyên) → WinRT
  `Options.SpeakingRate`. WinRT cho phép `0.5..6.0`, nhưng chỉ map tới **`0.5..3.0`**: audio này
  nuôi một bộ ASR chứ không nuôi tai người, và đọc quá nhanh làm giảm độ chính xác phiên âm nên
  phần trên của dải là giá trị không dùng được. Menu "Tốc độ" giữ nguyên `-5..5`.
- Giữ semaphore tuần tự hoá như `SapiTtsEngine`: `SpeechSynthesizer` của WinRT cũng không
  phải thread-safe, và `SynthesizeAsync` vẫn bị gọi từ thread pool.

### 3.2 Một giọng cho cả lần đọc, không tách đoạn

Hai chiều sai **không cân nhau**, và đây là lý do trung tâm của thiết kế:

- Giọng Việt đọc từ tiếng Anh → ra âm của người Việt nói tiếng Anh. Typeless đang ở chế độ
  hỗn hợp (Anh + Việt + Nhật) nên nghe được thứ đó.
- Giọng Anh đọc chữ Việt → không có âm vị cho `ô ơ ư đ` và thanh điệu. Không cứu được.

Nên tách theo từ không chỉ khó mà còn **có hại**: bộ tách sẽ sai thường xuyên (dấu tiếng Việt
là tín hiệu mạnh, nhưng thuật ngữ tiếng Anh và tiếng Việt không dấu đều là ASCII thuần), mỗi
lần sai là một từ bị đọc bằng âm vị sai ngay giữa câu, và việc ghép PCM từ nhiều giọng khác
sample rate chèn thêm khoảng ngắt — làm ASR tệ hơn chứ không tốt hơn.

### 3.3 Ngưỡng thấp và bất đối xứng, không phải luật đa số

Từ tính bất đối xứng ở 3.2: **chỉ cần một lượng dấu tiếng Việt đáng kể là dùng giọng Việt**,
không cần chiếm đa số. Ngưỡng mặc định 5% chữ cái có dấu. Văn bản không có dấu nào mới dùng
giọng Anh.

Giới hạn đã biết: tiếng Việt **viết không dấu** ("toi can deploy cai service nay") không có
tín hiệu nào để nhận và sẽ bị đọc bằng giọng Anh.

**Đã xác nhận với người dùng (2026-08-27): không cần xử lý.** Văn bản nguồn của họ luôn viết
đủ dấu. Nếu về sau gặp loại không dấu, hướng mở rộng là thêm danh sách hư từ Việt không dấu
(`toi cua nay cho khong duoc`…) làm tín hiệu phụ khi tỷ lệ dấu bằng 0 — sửa trong ruột
`LanguageDetector`, không đụng kiến trúc.

## 4. Kiến trúc

Chỉ tầng TTS thay đổi. Router, queue, hotkey, clipboard, tray: nguyên vẹn.

```
SpeechQueue  ──►  ITtsEngine.SynthesizeAsync(text, ct)
                       │
                       ├─► LanguageDetector.Detect(text)  ──►  "vi" | "en"
                       │
                       └─► WinRtTtsEngine
                             ├─ chọn voice theo ngôn ngữ đã nhận (nếu autoVoice)
                             ├─ SynthesizeTextToStreamAsync
                             └─ đọc WAV header ──► SynthesizedAudio(Pcm, WaveFormat)
```

## 5. Các thành phần

### 5.1 `LanguageDetector` — hàm thuần, không phụ thuộc gì

```csharp
public static class LanguageDetector
{
    // Trả "vi" nếu tỷ lệ chữ cái mang dấu tiếng Việt >= threshold, ngược lại "en".
    public static string Detect(string text, double threshold);
}
```

Cách đếm, dùng thuần stdlib không cần bảng tra:

1. `text.Normalize(NormalizationForm.FormD)` — tách dấu tổ hợp ra khỏi chữ gốc.
   `ă → a + U+0306`, `â → a + U+0302`, `ơ → o + U+031B`, `ế → e + U+0302 + U+0301`.
2. Đếm ký tự trong dải dấu tổ hợp `U+0300..U+036F`, cộng số lần xuất hiện `đ`/`Đ`
   (`U+0111`/`U+0110` — chữ riêng, không phân rã nên phải đếm tay).
3. Mẫu số: số chữ cái Latin trong văn bản gốc.
4. Không có chữ cái nào → trả `"en"`, không chia cho 0.

Các nguyên âm `à á è é ì í ò ó ù ú` cũng có trong tiếng Pháp/Tây Ban Nha/Ý, nhưng lựa chọn ở
đây là nhị phân Việt–Anh và tiếng Anh không dùng dấu, nên chúng là tín hiệu Việt hợp lệ.

### 5.2 `ITtsEngine` — chữ ký giữ nguyên, thêm một thành viên

Giữ nguyên `SynthesizeAsync`, `GetVoices`, `SelectVoice`, `SetRate`, `SetVolume` để
`SpeechQueue` và `TrayApp` không phải sửa. Thêm:

```csharp
// Đặt giọng dùng cho từng ngôn ngữ, ngưỡng nhận dạng, và bật/tắt tự chọn.
void ConfigureAutoVoice(bool enabled,
                        IReadOnlyDictionary<string, string> voiceByLanguage,
                        double vietnameseThreshold);
```

`WinRtTtsEngine.SynthesizeAsync` khi `autoVoice` bật: gọi `LanguageDetector.Detect`, tra
`voiceByLanguage`, đặt `Voice` rồi tổng hợp. Khi tắt: dùng giọng đã `SelectVoice` như hiện tại.

Ngưỡng phải đi qua đây chứ không đọc trực tiếp từ `AppSettings`: `LanguageDetector` là hàm
thuần và engine không được phụ thuộc vào tầng cấu hình, cùng lý do với `Func<AppSettings>`
mà `SpeechQueue` đang nhận.

Một thay đổi hành vi cần biết trước: `GetVoices()` giờ trả về tập OneCore, tức **31 giọng thay
vì 12** trên máy đích. Menu "Giọng" trong tray sẽ dài hơn hẳn và xuất hiện những giọng trước
đây không thấy (Mark, Katja, Ayumi, Ichiro…). Không phải lỗi, nhưng nếu danh sách dài gây khó
dùng thì lọc theo ngôn ngữ là việc của lần sau, không đưa vào phạm vi này.

### 5.3 `TrayApp`

- Thêm checkbox **"Tự chọn giọng theo ngôn ngữ"**, buộc vào `tts.autoVoice`.
- Menu "Giọng": giữ nguyên hành vi, nhưng chọn tay một giọng sẽ **tự bỏ tick** checkbox trên —
  chọn tay nghĩa là muốn tay.
- Giọng theo từng ngôn ngữ cấu hình trong `settings.json`, không đưa lên tray. Không đủ giá
  trị để chiếm chỗ trong menu.

## 6. Cấu hình

```json
{
  "tts": {
    "voice": "Microsoft Zira Desktop",
    "autoVoice": true,
    "voiceByLanguage": {
      "vi": "Microsoft An",
      "en": "Microsoft Zira Desktop"
    },
    "vietnameseThreshold": 0.05,
    "rate": 0,
    "volume": 100
  }
}
```

- `autoVoice` mặc định `true`.
- `voiceByLanguage` thiếu khoá nào thì ngôn ngữ đó lùi về `voice`.
- `vietnameseThreshold` kẹp `0.0..1.0`, mặc định `0.05`.
- `voice` giữ nguyên ý nghĩa cũ: giọng dùng khi `autoVoice` tắt, và là đường lùi chung.
- Tên giọng vi-VN **đã xác nhận bằng đo thực** ngày 2026-08-27 sau khi cài gói:
  token `MSTTS_V110_viVN_An`, `DisplayName` = `Microsoft An`, `Language` = `vi-VN`.
  Ghi đúng chuỗi `Microsoft An` vào `DefaultJson`.

## 7. Bất biến an toàn

**Không có bất biến nào thay đổi.** BB-1 (số lần gửi phím tắt luôn chẵn), BB-2 (không bao giờ
lùi về loa mặc định), BB-3 (không bật tool khi không có gì để đọc), BB-4 (từ chối khi hai
hotkey trùng nhau) đều nằm ở `SpeechQueue`, `AudioRouter` và `SettingsLoader` — không tầng nào
trong số đó bị sửa.

Một điểm cần giữ khi thực thi: `SynthesizeAsync` vẫn phải ném khi thất bại chứ không trả PCM
rỗng. BB-3 dựa vào việc tổng hợp lỗi thì không bật tool; trả mảng rỗng sẽ lách qua chỗ đó và
bật tool để phát sự im lặng.

## 8. Xử lý lỗi

| Tình huống | Hành vi |
|---|---|
| Chưa cài gói vi-VN, văn bản nhận ra là Việt | Lùi về giọng `voice`, balloon **cảnh báo** một lần nêu rõ tên gói cần cài. Vẫn đọc, không chặn. |
| `voiceByLanguage` trỏ tới giọng không tồn tại | Lùi về `voice`, cảnh báo nêu tên giọng sai. |
| `voice` cũng không tồn tại | Lùi về giọng en-US đầu tiên có sẵn, cảnh báo. Giống hành vi hiện tại. |
| WinRT `SynthesizeTextToStreamAsync` ném | Ném ra ngoài để `SpeechQueue` bắt → không bật tool (BB-3), balloon lỗi. |
| WAV header đọc được nhưng định dạng lạ | Ném, kèm thông báo nêu định dạng đọc được. Không đoán bừa rồi phát nhiễu vào cable. |

Cảnh báo thiếu giọng vi-VN phát **một lần cho mỗi lần tải lại cấu hình**, không phát mỗi câu —
Windows chặn balloon liên tiếp và người dùng sẽ mất luôn cảnh báo thật.

## 9. Cửa spike — chặn trước khi thực thi

Giả định trung tâm của toàn bộ thiết kế: **Typeless phiên âm đúng từ tiếng Anh do giọng Việt
đọc.** Nếu sai thì cả mục 3.2 và 3.3 sụp, và phải quay lại phương án tách đoạn.

Kiểm trước khi viết engine, bằng script bỏ đi không vào `src/`:

1. Người dùng cài gói: `Add-WindowsCapability -Online -Name "Language.TextToSpeech~~~vi-VN~0.0.1.0"`
2. Script ~15 dòng dùng WinRT tổng hợp một câu lẫn Việt–Anh, bơm thẳng vào `CABLE Input`.
3. Bật Typeless, đối chiếu chữ nó ra với văn bản gốc.

KẾT QUẢ 2026-08-27: **ĐẠT.** WinRT thấy `vi-VN Microsoft An`; Typeless phiên âm đúng các từ
tiếng Anh do giọng Việt đọc. Giả định trung tâm được xác nhận bằng dữ liệu thật, nên mục 3.2
(một giọng, không tách đoạn) và 3.3 (ngưỡng thấp bất đối xứng) đứng vững. Toàn bộ sự phức tạp
của phương án tách theo từ không cần tồn tại.

## 10. Chiến lược kiểm thử

### Test tự động

`LanguageDetector` là hàm thuần nên phủ được kín:

- Câu Việt có dấu → `"vi"`.
- Câu Anh thuần → `"en"`.
- Câu Việt lẫn thuật ngữ Anh, dấu dưới ngưỡng nhưng vẫn có → `"vi"` (kiểm chính tính bất đối xứng).
- Chuỗi rỗng, chuỗi chỉ có số và dấu câu → `"en"`, không ném, không chia cho 0.
- `đ`/`Đ` một mình không kèm dấu nào khác → tính là tín hiệu Việt.
- Ngưỡng biên: tỷ lệ đúng bằng `threshold` → `"vi"` (dùng `>=`).

`WinRtTtsEngine` cần máy thật có giọng nên test chạy trực tiếp như `SapiTtsEngine` hiện tại,
kèm đường lùi bỏ qua khi thiếu giọng.

Map tốc độ: hợp đồng `ITtsEngine.SetRate` là **−10..10** (giữ từ §6.3 thiết kế gốc), tray chỉ
phơi ra −5..5. Test biên `−10 → 0.5`, `10 → 3.0`, và `0 → 1.0`. Lưu ý map không tuyến tính hai
phía quanh 1.0: nửa âm trải 0.5..1.0, nửa dương trải 1.0..3.0, nên phải test riêng từng nửa.

### Kiểm tra thủ công

Bổ sung vào `2026-08-18-virtual-mic-tts-manual-checklist.md`:

- Văn bản Việt lẫn Anh → giọng Việt đọc, Typeless ra đúng cả phần Việt và phần Anh.
- Văn bản Anh thuần → giọng Anh đọc.
- Bỏ tick "Tự chọn giọng theo ngôn ngữ" → mọi văn bản dùng giọng đã chọn tay.
- Chọn tay một giọng trong menu "Giọng" → checkbox tự bỏ tick.
- Gỡ gói vi-VN rồi đọc văn bản Việt → cảnh báo nêu tên gói, vẫn đọc bằng giọng lùi, không crash.
- Tiếng Việt viết không dấu → xác nhận bị đọc bằng giọng Anh (giới hạn đã biết, không phải lỗi).

## 11. Tiêu chí hoàn thành

1. Spike ở mục 9 đạt.
2. `dotnet test` xanh toàn bộ, gồm test mới của `LanguageDetector` và map tốc độ.
3. Văn bản Việt lẫn Anh đọc bằng giọng Việt, Typeless phiên âm đúng cả hai phần.
4. Văn bản Anh thuần vẫn đọc bằng giọng Anh như trước — không hồi quy.
5. Bốn bất biến BB-1..BB-4 vẫn giữ, chứng minh bằng bộ test hiện có chạy lại không sửa.
6. Checklist thủ công mục 10 chạy hết trên máy đã cài gói vi-VN.
