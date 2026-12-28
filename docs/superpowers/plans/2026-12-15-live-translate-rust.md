# LiveTranslate Rust + iced Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Viết lại LiveTranslate (C#, `src/LiveTranslate`) bằng Rust, giữ nguyên hành vi lõi, và thay menu
khay bằng một cửa sổ iced theo bố cục "Bảng điều khiển".

**Architecture:** Workspace `rust/` gồm ba crate:
- `lt-core`: logic thuần đã test, lớp vỏ WASAPI, phiên WebSocket và engine;
- `lt-cli`: binary console phục vụ phát triển, để chạy thật lõi trước khi có UI;
- `lt-app`: cửa sổ iced.

Mỗi chiều dịch chạy trên một thread riêng có tokio runtime riêng, và gửi sự kiện ra UI qua channel.

**Tech Stack:**
- Rust stable 1.99 (MSVC);
- `wasapi` cho âm thanh, `rubato` để resample;
- `tokio` + `tokio-util` (`CancellationToken`) + `tokio-tungstenite` (rustls) cho WebSocket;
- `serde_json` (feature `preserve_order`) + `jsonc-parser` (feature `serde`) cho cấu hình;
- `base64`, `chrono`;
- crate `windows` (`GetAsyncKeyState`);
- `iced` (bản stable mới nhất).

**Spec:** `docs/superpowers/specs/2026-12-15-live-translate-rust-design.md`. Executor đọc cả spec. Nguồn
chuẩn về hành vi là code C# trong `src/LiveTranslate` và test trong `tests/LiveTranslate.Tests`.

## Global Constraints

- Chỉ Windows 10/11 x64; WASAPI chế độ shared.
- Mọi thông điệp cho người dùng bằng tiếng Việt, **giữ đúng chữ của bản C#**. Ngoại lệ duy nhất: đuôi
  thông điệp thiếu `apiKey` đổi thành "…rồi điền vào ⚙ Cài đặt" (spec §6).
- Không thông điệp, dòng log hay chuỗi UI nào được chứa `apiKey` hoặc nội dung `settings.json`.
- Mặc định cấu hình:
  - `model` = `models/gemini-3.5-live-translate-preview`;
  - `targetLanguageCode` = `vi`, `echoTargetLanguage` = `true`;
  - `capture.deviceMatch` = `CABLE Input (VB-Audio Virtual Cable)`, `output.deviceMatch` = `Headphones`;
  - `gate.threshold` = `0.005`, `gate.hangoverMs` = `600`, `session.rotateAfterSeconds` = `510`;
  - `speak`: `targetLanguageCode` = `ja`, `echoTargetLanguage` = `true`, `capture.deviceMatch` = `""`,
    `output.deviceMatch` = `Hi-Fi Cable Input (VB-Audio Hi-Fi Cable)`, `pushToTalk.key` = `F8`,
    `pushToTalk.tailMs` = `300`, `gate.threshold` = `0`, `gate.hangoverMs` = `0`.
- Hằng số giao thức:
  - nhận và gửi lên: WIRE_RATE 16000, CHUNK_BYTES 3200;
  - nhận về: BACK_RATE 24000;
  - pacer 32000 byte/s, bù tối đa 2 giây;
  - xoay phiên < 540 giây;
  - tối đa 5 lần hỏng liên tiếp;
  - backoff `1 << clamp(n-1,0,4)` giây;
  - flush sau khi nhả phím 1000 ms;
  - chờ vòng nhận 2 giây;
  - Stop chờ tối đa 5 giây.
- Bộ đệm: capture 10 giây, player 30 giây, tràn thì bỏ mẫu cũ. Player hết dữ liệu thì phát im lặng,
  không bao giờ kết thúc luồng.
- Khớp thiết bị theo chuỗi con, không phân biệt hoa thường, lấy thiết bị đầu tiên. Không thấy thì báo
  lỗi kèm danh sách, **không** tự chọn thiết bị khác.
- Chưa xoá `src/LiveTranslate` hay `tests/LiveTranslate.Tests`. Việc đó là một bước riêng, chờ người
  dùng xác nhận sau checklist tay.
- Lệnh test: `cargo test --manifest-path rust/Cargo.toml`. Mọi lệnh cargo chạy từ gốc repo.

## Review Focus

1. **`settings.json` có BOM UTF-8.** Notepad trên Windows hay lưu kèm BOM. Phải nạp bình thường, không
   báo "không phải JSON hợp lệ". → test ở Task 4.
2. **Tên thiết bị có chữ Unicode** (ví dụ `Tai nghe (Âm thanh USB)`) và `deviceMatch` viết hoa thường
   khác (`tai nghe (âm`). Phải khớp, nên dùng `to_lowercase()` chứ không dùng so sánh ASCII. → test ở
   Task 6.
3. **Tên phím có khoảng trắng hoặc viết thường** (`" f8 "`). Phải nhận ra là F8 như `Enum.TryParse`.
   → test ở Task 4.
4. **Mảnh transcript rỗng hoặc chỉ có khoảng trắng** từ server. Không được tạo dòng trống trong ô
   transcript. → test ở Task 9.
5. **Thư mục exe có dấu cách hoặc chữ Unicode** (ví dụ `D:\Công cụ\Live Translate\`). Log và settings
   vẫn tạo và ghi được. → test ở Task 6.

---

## File Structure

```
rust/
  Cargo.toml                      workspace: members lt-core, lt-cli, lt-app; [workspace.dependencies]
  lt-core/
    Cargo.toml
    src/lib.rs                    pub mod khai báo
    src/energy_gate.rs            Task 1
    src/wire_pacer.rs             Task 1
    src/session_clock.rs          Task 2
    src/reconnect.rs              Task 2 (gồm fn backoff)
    src/push_to_talk.rs           Task 2
    src/protocol.rs               Task 3
    src/settings/mod.rs           Task 4: AppSettings, SpeakSettings, from_json, load, apply_to
    src/settings/validate.rs      Task 4
    src/settings/keys.rs          Task 4: tên phím → VK
    src/settings/writer.rs        Task 5
    src/transcript_log.rs         Task 6
    src/device_match.rs           Task 6
    src/audio/mod.rs              Task 7: Flow, Device, list_names, find, NotFound
    src/audio/capture.rs          Task 7
    src/audio/player.rs           Task 7
    src/audio/probe.rs            Task 7
    src/net.rs                    Task 8: LiveSession
    src/engine.rs                 Task 8: vòng phiên, vòng gửi, vòng nhận
    src/run.rs                    Task 8: TranslationRun, Direction, Event
  lt-cli/src/main.rs              Task 7 (probe), Task 8 (listen/speak)
  lt-app/
    src/main.rs                   Task 9: khởi động, --probe, iced::application
    src/app.rs                    Task 9: State, Message, update, view màn chính
    src/transcript.rs             Task 9: ghép mảnh, giới hạn 500 dòng
    src/settings_screen.rs        Task 10
```

Test của `lt-core` nằm cùng file nguồn (`#[cfg(test)] mod tests`). Tên test giữ nguyên tên `[Fact]` C#,
đổi sang snake_case viết thường (ví dụ `Peak_cua_im_lang_tuyet_doi_la_khong` →
`peak_cua_im_lang_tuyet_doi_la_khong`).

**Quy tắc port test (áp dụng cho mọi bước "port test"):**
- Mỗi `[Fact]`/`[Theory]` trong file C# được nêu thành một `#[test]`, cùng đầu vào và cùng assert.
  `[Theory]` có `InlineData` thì lặp qua bảng trong một test.
- `Assert.Throws<InvalidOperationException>` → `Err(msg)`, kiểm chuỗi y như C#.
- `TimeSpan` → `Duration`.

---

### Task 1: Workspace + `energy_gate` + `wire_pacer`

**Files:**
- Create: `rust/Cargo.toml`, `rust/lt-core/Cargo.toml`, `rust/lt-core/src/lib.rs`,
  `rust/lt-core/src/energy_gate.rs`, `rust/lt-core/src/wire_pacer.rs`
- Modify: `.gitignore` (thêm `rust/target/`)

**Interfaces:**
- Produces:
  - `energy_gate::EnergyGate::new(threshold: f32, hangover: Duration) -> EnergyGate`
  - `EnergyGate::peak(pcm16: &[u8]) -> f32`
  - `EnergyGate::should_send(&mut self, pcm16: &[u8], now: Duration) -> bool`
  - `wire_pacer::BYTES_PER_SECOND: i64 = 32_000`
  - `WirePacer::new()`
  - `WirePacer::may_produce(&mut self, elapsed: Duration) -> bool`
  - `WirePacer::produced(&mut self, bytes: usize)`

- [ ] **Step 1: Tạo workspace.** `rust/Cargo.toml`:
  - `resolver = "2"`, members `["lt-core"]` (Task 7 thêm `lt-cli`, Task 9 thêm `lt-app`);
  - khai báo sẵn trong `[workspace.dependencies]` mọi crate của Tech Stack, để các task sau chỉ việc
    `x.workspace = true`.

  Thêm `rust/target/` vào `.gitignore`.
- [ ] **Step 2: Port test** `EnergyGateTests.cs` (11 test) và `WirePacerTests.cs` (8 test) vào
  `#[cfg(test)]` của hai module.
- [ ] **Step 3:** `cargo test --manifest-path rust/Cargo.toml` → FAIL (chưa có hàm).
- [ ] **Step 4: Cài đặt.**
  - `EnergyGate`: `last_voice: Option<Duration>`. Gặp chunk có `peak > threshold` (lớn hơn hẳn) thì
    cập nhật `last_voice`. Trả `true` khi `last_voice` có giá trị và `now - last_voice <= hangover`.
    Dùng `saturating_sub`. `peak` lấy giá trị tuyệt đối lớn nhất của các mẫu i16 LE chia 32768.
  - `WirePacer`: `produced: i64`. `due = elapsed.as_secs_f64() * 32000`. Nếu
    `produced < due - 2*32000` thì gán `produced = due - 2*32000`. Trả `produced < due`.
- [ ] **Step 5:** chạy lại → PASS 19 test.
- [ ] **Step 6: Commit** `feat(rust): workspace, energy_gate, wire_pacer`.

### Task 2: `session_clock`, `reconnect`, `push_to_talk`

**Files:**
- Create: `rust/lt-core/src/session_clock.rs`, `rust/lt-core/src/reconnect.rs`,
  `rust/lt-core/src/push_to_talk.rs`

**Interfaces:**
- Produces:
  - `SessionClock::new(rotate_after: Duration)`
  - `SessionClock::session_opened(&mut self, now: Duration)`
  - `SessionClock::go_away_received(&mut self)`
  - `SessionClock::should_rotate(&self, now: Duration) -> bool`
  - `reconnect::MAX_CONSECUTIVE_FAILURES: u32 = 5`
  - `ReconnectPolicy::new()`
  - `ReconnectPolicy::is_fatal(close_reason: &str) -> bool`
  - `ReconnectPolicy::reset(&mut self)`
  - `ReconnectPolicy::should_retry(&mut self, close_reason: &str) -> bool`
  - `ReconnectPolicy::consecutive_failures(&self) -> u32`
  - `reconnect::backoff(consecutive_failures: u32) -> Duration`
  - `push_to_talk::TalkDecision { Drop, Send, Flush, EndTurn }` (derive `Debug, PartialEq, Eq, Clone, Copy`)
  - `PushToTalkGate::new(tail: Duration, flush: Duration)`
  - `PushToTalkGate::next(&mut self, held: bool, now: Duration) -> TalkDecision`

- [ ] **Step 1: Port test** `SessionClockTests.cs` (6), `ReconnectPolicyTests.cs` (7),
  `PushToTalkGateTests.cs` (6), `PushToTalkGateFlushTests.cs` (3). Thêm test `backoff_1_2_4_8_16`:
  `backoff(1)==1s, backoff(2)==2s, backoff(3)==4s, backoff(4)==8s, backoff(5)==16s, backoff(9)==16s, backoff(0)==1s`.
- [ ] **Step 2:** chạy → FAIL.
- [ ] **Step 3: Cài đặt** theo C# (`Core/SessionClock.cs`, `Core/ReconnectPolicy.cs`,
  `Core/PushToTalkGate.cs`).
  - `is_fatal`: chứa `"1011"`, hoặc chứa `"exhausted"` không phân biệt hoa thường.
  - `should_retry`: trả `false` nếu `is_fatal`; nếu không thì `failures += 1` rồi trả
    `failures < 5` (tăng trước khi so).
- [ ] **Step 4:** chạy → PASS.
- [ ] **Step 5: Commit** `feat(rust): session_clock, reconnect, push_to_talk`.

### Task 3: `protocol`

**Files:**
- Create: `rust/lt-core/src/protocol.rs`

**Interfaces:**
- Produces:
  - `DEFAULT_MODEL: &str = "models/gemini-3.5-live-translate-preview"`
  - `WIRE_RATE: u32 = 16_000`, `BACK_RATE: u32 = 24_000`, `CHUNK_BYTES: usize = 3200`
  - `build_url(api_key: &str) -> String`
  - `setup(model: &str, target_language_code: &str, echo_target_language: bool, resume_handle: Option<&str>) -> String`
  - `audio_chunk(pcm16: &[u8]) -> String`
  - `parse(json: &str) -> Result<ServerEvent, serde_json::Error>`
  - ```rust
    #[derive(Debug, Default, PartialEq)]
    pub struct ServerEvent {
        pub setup_complete: bool,
        pub input_transcript: Option<String>,
        pub input_language: Option<String>,
        pub output_transcript: Option<String>,
        pub audio: Option<Vec<u8>>,
        pub resumption_handle: Option<String>,
        pub go_away_time_left: Option<String>,
    }
    ```

- [ ] **Step 1: Port test** `LiveMessagesTests.cs` (22) và `LiveSessionUrlTests.cs` (5). Các assert về
  hình dạng JSON thì parse kết quả bằng `serde_json::Value` rồi kiểm từng đường dẫn, không so chuỗi
  nguyên văn.
- [ ] **Step 2:** chạy → FAIL.
- [ ] **Step 3: Cài đặt** theo spec §4 và `Core/LiveMessages.cs`.
  - URL: endpoint cố định + `?key=` + percent-encode toàn bộ ký tự ngoài `A-Za-z0-9-_.~`.
  - `setup`: các trường transcription ở cấp `setup`. Chỉ gắn `sessionResumption` khi handle có giá trị
    và không rỗng.
  - `audio_chunk`: base64 STANDARD (có padding).
  - `parse`: `goAway` mà không có `timeLeft` → `Some("")`. `timeLeft` lấy dạng chuỗi của giá trị JSON:
    chuỗi thì lấy nguyên, kiểu khác thì `to_string()`. Audio là nối các `inlineData.data` theo thứ
    tự; part không có `inlineData` thì bỏ qua; không có byte nào thì `None`. Handle rỗng → `None`.
- [ ] **Step 4:** chạy → PASS.
- [ ] **Step 5: Commit** `feat(rust): protocol Gemini Live`.

### Task 4: `settings` — nạp, kiểm, phím, áp chiều nói

**Files:**
- Create: `rust/lt-core/src/settings/mod.rs`, `rust/lt-core/src/settings/validate.rs`,
  `rust/lt-core/src/settings/keys.rs`

**Interfaces:**
- Produces:
  - ```rust
    #[derive(Debug, Clone, PartialEq)]
    pub struct AppSettings {
        pub api_key: String, pub model: String, pub target_language_code: String,
        pub echo_target_language: bool, pub capture_device_match: String,
        pub output_device_match: String, pub gate_threshold: f32, pub gate_hangover_ms: i32,
        pub rotate_after_seconds: i32, pub speak: Option<SpeakSettings>,
    }
    #[derive(Debug, Clone, PartialEq)]
    pub struct SpeakSettings {
        pub target_language_code: String, pub echo_target_language: bool,
        pub capture_device_match: String, pub output_device_match: String,
        pub push_to_talk_key: PushKey, pub push_to_talk_tail_ms: i32,
        pub gate_threshold: f32, pub gate_hangover_ms: i32,
    }
    #[derive(Debug, Clone, PartialEq)]
    pub struct PushKey { pub name: String, pub vk: u16 }   // name: tên chuẩn, ví dụ "F8"
    ```
  - `impl Default for AppSettings` (speak = None) và `impl Default for SpeakSettings`, theo Global
    Constraints.
  - `SpeakSettings::apply_to(&self, shared: &AppSettings) -> AppSettings`
  - `settings::from_json(text: &str) -> Result<AppSettings, String>`
  - `settings::load(path: &Path) -> Result<AppSettings, String>`
  - `settings::parse_tree(text: &str) -> Result<serde_json::Value, String>`: BOM, comment, dấu phẩy thừa
  - `settings::get_ci<'a>(obj: &'a serde_json::Map<String, Value>, name: &str) -> Option<&'a Value>`
  - `validate::validate(s: &AppSettings) -> Option<String>`
  - `validate::validate_before_start(s: &AppSettings) -> Option<String>`
  - `validate::MAX_ROTATE_AFTER_SECONDS: i32 = 540`
  - `validate::KEY_NOT_SWALLOWED: &str`
  - `keys::parse_key(name: &str) -> Option<PushKey>`

- [ ] **Step 1: Port test** `SettingsLoaderTests.cs` (8), `SettingsValidatorTests.cs` (15),
  `SpeakSettingsTests.cs` (11). Thêm các test sau:
  - `bom_utf8_van_nap_duoc`: `from_json("\u{feff}{\"apiKey\":\"k\"}")` → `Ok`, `api_key == "k"`
    (Review Focus 1);
  - `comment_va_phay_thua_duoc_chap_nhan`: `from_json("{ // c\n \"apiKey\":\"k\", /* x */ }")` → `Ok`;
  - `ten_khoa_khong_phan_biet_hoa_thuong`: `{"APIKEY":"k","Capture":{"DEVICEMATCH":"X"}}` →
    `api_key == "k"`, `capture_device_match == "X"`;
  - `ten_phim_co_khoang_trang_va_viet_thuong`: `parse_key(" f8 ")` → `Some(PushKey{name:"F8", vk:0x77})`
    (Review Focus 3);
  - `bang_phim_toi_thieu`: tên → VK trong `F1`=0x70, `F24`=0x87, `A`=0x41, `D0`=0x30,
    `NumPad0`=0x60, `Pause`=0x13, `Scroll`=0x91, `Insert`=0x2D, `Home`=0x24, `End`=0x23,
    `PageUp`=0x21, `PageDown`=0x22, `Oem3`=0xC0;
  - `parse_key("Control")`, `parse_key("F8, Shift")`, `parse_key("None")`, `parse_key("Khong")` → `None`;
  - `thieu_key_bao_dien_vao_cai_dat`: `validate_before_start(&AppSettings::default())` chứa
    `"rồi điền vào ⚙ Cài đặt"` và không chứa `"tải lại cấu hình"`.
- [ ] **Step 2:** chạy → FAIL.
- [ ] **Step 3: Cài đặt.**
  - `parse_tree`: bỏ BOM `\u{feff}` ở đầu, rồi gọi `jsonc_parser::parse_to_serde_value`, bật comment và
    dấu phẩy thừa. Lỗi → `"settings.json không phải JSON hợp lệ (dòng {n})."` với `n` tính từ vị trí lỗi.
    Không bao giờ chèn văn bản gốc vào thông điệp.
  - `from_json`: gốc phải là object. Đọc từng khoá bằng `get_ci`, ở mọi cấp. Khoá vắng hoặc `null` thì
    lấy mặc định. Kiểu sai (ví dụ `"threshold": "x"`) → lỗi
    `"settings.json: <đường dẫn khoá> sai kiểu."`. Có `speak` (object) thì dựng `SpeakSettings`
    trên `SpeakSettings::default()`. Phím sai tên → thông điệp C# của `ParseKey`, giữ nguyên chữ.
    Cuối cùng chạy `validate`; có lỗi thì `Err`.
  - `load`: đọc file lỗi → `"Không đọc được settings.json tại {path}."`.
  - `validate`: port nguyên `Config/SettingsValidator.cs`, cùng thứ tự kiểm và cùng chữ. `PushKey`
    luôn hợp lệ vì `parse_key` đã lọc, nên bỏ nhánh kiểm phím của C#.
  - `keys`: bảng hằng `&[(&str, u16)]` gồm các phím đơn có tên trong `System.Windows.Forms.Keys` với
    VK 1..=254, tối thiểu đủ bảng ở Step 1 cộng mọi tên `Oem*`, phím điều hướng, `Space`, `Tab`,
    `Escape`, `Back`, `Return`/`Enter`. Lookup: `trim()` rồi so không phân biệt hoa thường. Trả tên
    chuẩn của bảng.
  - `apply_to`: theo `SpeakSettings.ApplyTo`, kết quả có `speak = None`.
- [ ] **Step 4:** chạy → PASS.
- [ ] **Step 5: Commit** `feat(rust): settings nạp, kiểm, phím push-to-talk`.

### Task 5: `settings::writer`

**Files:**
- Create: `rust/lt-core/src/settings/writer.rs`

**Interfaces:**
- Consumes: `settings::parse_tree`, `settings::get_ci` (Task 4)
- Produces:
  - `writer::patch(json: &str, edits: &[(&str, serde_json::Value)]) -> Result<String, String>`. Đường
    dẫn dạng chấm, ví dụ `"speak.pushToTalk.key"`; một đoạn duy nhất (`"apiKey"`) là khoá ở gốc.
  - `writer::patch_device_match(json: &str, section: &str, device_name: &str) -> Result<String, String>`,
    bằng `patch(json, &[(&format!("{section}.deviceMatch"), Value::String(..))])`.

- [ ] **Step 1: Port test** `SettingsWriterTests.cs` (4) và `SettingsWriterNestedTests.cs` (3) cho
  `patch_device_match`. Thêm:
  - `patch_nhieu_truong_mot_lan`: `patch("{\"apiKey\":\"a\",\"x\":1}", [("apiKey","b"), ("gate.threshold",0.01)])`
    → nạp lại có `apiKey=="b"`, `gate.threshold==0.01`, `x==1`;
  - `giu_thu_tu_khoa`: với `{"b":1,"a":2}`, sau khi vá `b`, chuỗi kết quả vẫn có `"b"` trước `"a"`.
- [ ] **Step 2:** chạy → FAIL.
- [ ] **Step 3: Cài đặt.** Dùng `parse_tree`; gốc không phải object →
  `"settings.json phải là một đối tượng JSON."`. Đi theo từng đoạn: tìm khoá đang có bằng so sánh không
  phân biệt hoa thường và dùng đúng tên khoá đó; chưa có, hoặc không phải object, thì tạo object mới.
  Ghi bằng `serde_json::to_string_pretty`.
- [ ] **Step 4:** chạy → PASS.
- [ ] **Step 5: Commit** `feat(rust): settings writer vá cây JSON`.

### Task 6: `transcript_log` + `device_match`

**Files:**
- Create: `rust/lt-core/src/transcript_log.rs`, `rust/lt-core/src/device_match.rs`

**Interfaces:**
- Produces:
  - `transcript_log::file_name_for(at: chrono::NaiveDateTime, suffix: Option<&str>) -> String`
  - `TranscriptLog::create(dir: &Path, now: NaiveDateTime, suffix: Option<&str>) -> io::Result<TranscriptLog>`
  - `TranscriptLog::line(&self, text: &str)`: `&self`, có `Mutex` bên trong, gọi được từ nhiều thread
  - `TranscriptLog::path(&self) -> &Path`
  - `device_match::find_index(names: &[String], pattern: &str) -> Option<usize>`
  - `device_match::is_current(name: &str, pattern: &str) -> bool`: pattern rỗng hoặc chỉ khoảng trắng → `false`

- [ ] **Step 1: Port test** `TranscriptLogTests.cs` (3) và `TranscriptLogSuffixTests.cs` (2), ghi vào
  thư mục tạm dưới `std::env::temp_dir()`. Thêm:
  - `ghi_duoc_vao_thu_muc_co_dau_cach_va_unicode`: tạo log trong `temp_dir()/"Công cụ thử"/"Live Translate"`,
    ghi `"GỐC [vi] xin chào"`, đọc lại thấy đúng dòng đó, file bắt đầu bằng BOM `EF BB BF`
    (Review Focus 5);
  - `khop_chuoi_con_khong_phan_biet_hoa_thuong`;
  - `khop_unicode_khac_hoa_thuong`: `find_index(["Speakers", "Tai nghe (Âm thanh USB)"], "tai nghe (âm")`
    == `Some(1)` (Review Focus 2);
  - `pattern_rong_khong_khop_gi`;
  - `lay_thiet_bi_dau_tien_khop`;
  - `is_current_rong_la_false`.
- [ ] **Step 2:** chạy → FAIL.
- [ ] **Step 3: Cài đặt.**
  - Tên file: `"%Y-%m-%d_%H%M%S"` + `_suffix` + `.log`.
  - `create`: `create_dir_all`, mở ở chế độ append, ghi BOM nếu file mới, flush sau mỗi dòng. Sau khi
    dispose thì `line` không làm gì.
  - So khớp tên: `name.to_lowercase().contains(&pattern.to_lowercase())`.
- [ ] **Step 4:** chạy → PASS.
- [ ] **Step 5: Commit** `feat(rust): transcript log, khớp tên thiết bị`.

### Task 7: Âm thanh WASAPI + `lt-cli probe`

Không unit test. Kiểm bằng chạy thật trên máy có VB-CABLE.

**Files:**
- Create: `rust/lt-core/src/audio/{mod,capture,player,probe}.rs`, `rust/lt-cli/Cargo.toml`,
  `rust/lt-cli/src/main.rs`
- Modify: `rust/Cargo.toml` (thêm member `lt-cli`)

**Interfaces:**
- Consumes: `device_match::find_index` (Task 6), `protocol::{WIRE_RATE, BACK_RATE}` (Task 3)
- Produces:
  - `audio::Flow { Render, Capture }`
  - `audio::list_names(flow: Flow) -> Result<Vec<String>, String>`: chỉ endpoint Active
  - `audio::find(flow: Flow, pattern: &str) -> Result<audio::Device, audio::FindError>`
  - `audio::FindError { NotFound { available: Vec<String> }, Os(String) }`
  - `audio::not_found_message(key: &str, pattern: &str, available: &[String]) -> String`: chữ y như
    `TranslationRun.NotFound` của C#
  - `audio::Device`: bọc thiết bị của crate `wasapi`, có `name(&self) -> &str`
  - `CaptureSource::start(device: Device, loopback: bool) -> Result<CaptureSource, String>`
  - `CaptureSource::read(&self, out: &mut [u8]) -> usize`: PCM i16 LE mono 16 kHz; 0 = chưa có
  - `CaptureSource::discard_backlog(&self)`
  - `CaptureSource::fault(&self) -> Option<String>`
  - `CaptureSource::device_name(&self) -> &str`
  - `Drop` dừng thread thu
  - `StreamPlayer::start(device: Device) -> Result<StreamPlayer, String>`
  - `StreamPlayer::write(&self, pcm24k_mono_i16: &[u8])`
  - `StreamPlayer::fault(&self) -> Option<String>`
  - `StreamPlayer::device_name(&self) -> &str`
  - `Drop` dừng thread phát
  - `probe::measure(device: Device, duration: Duration) -> Result<ProbeResult, String>`
  - `ProbeResult { device_name: String, format: String, bytes: u64, peak: f32 }`

- [ ] **Step 1: Cài đặt `audio::mod`.**
  - COM: khởi tạo MTA trên mỗi thread chạm WASAPI.
  - `find`: liệt kê danh sách rồi gọi `find_index`; không thấy thì trả `NotFound` kèm danh sách.
- [ ] **Step 2: Cài đặt `CaptureSource`.**
  - Thread riêng mở audio client shared, dạng event-driven. `loopback = true` thì mở client **thu**
    trên device **phát** (loopback của crate `wasapi`).
  - Dữ liệu ở mix format → downmix mono f32 → `rubato` resample về 16000 → i16 LE → `Mutex<VecDeque<u8>>`
    giới hạn 10 giây (320 000 byte), tràn thì bỏ đầu.
  - Mọi lỗi WASAPI trong vòng thu, gồm `AUDCLNT_E_DEVICE_INVALIDATED`, ghi vào
    `fault: Mutex<Option<String>>` rồi thoát thread.
  - Dừng bằng cờ `AtomicBool`.
- [ ] **Step 3: Cài đặt `StreamPlayer`.**
  - Bộ đệm i16 24 kHz mono giới hạn 30 giây (1 440 000 byte), tràn thì bỏ đầu.
  - Thread phát render shared: lấy dữ liệu, resample 24000 → sample rate của mix format, nhân bản ra
    đủ số kênh, chuyển sang định dạng mẫu của mix format.
  - **Thiếu dữ liệu thì điền 0, không dừng.** Lỗi thì ghi `fault` rồi thoát.
- [ ] **Step 4: Cài đặt `probe::measure`** theo `Audio/DeviceProbe.cs`: loopback, đếm byte, chỉ tính
  peak khi mix format là float32. `format` là mô tả ngắn, ví dụ `"48000 Hz 2ch f32"`.
- [ ] **Step 5: `lt-cli`.**
  - `lt-cli devices`: in danh sách Render và Capture.
  - `lt-cli probe [match="CABLE Input"] [seconds=12]`: in 4 dòng như `Program.WriteProbeResult`.
  - `lt-cli loop <capture-match> <output-match> [--mic]`: mở `CaptureSource`, upsample 16k → 24k
    tuyến tính trong cli, đẩy sang `StreamPlayer` trong 10 giây. Dùng để nghe tận tai rằng thu và phát
    đều đúng.
- [ ] **Step 6: Chạy thật và ghi kết quả vào** `docs/superpowers/specs/2026-12-15-live-translate-rust-run.txt`:
  1. `cargo run -p lt-cli -- devices`: thấy `CABLE Input (VB-Audio Virtual Cable)` trong Render.
  2. Phát nhạc vào CABLE Input rồi chạy `cargo run -p lt-cli -- probe "CABLE Input (VB-Audio Virtual Cable)" 8`:
     byte > 0 và peak > 0. Không phát gì: byte vẫn > 0 (VB-CABLE luôn bơm im lặng), peak = 0.
  3. `loop "CABLE Input (VB-Audio Virtual Cable)" Headphones`: nghe được nhạc, không méo, không sai cao độ.
  4. `loop <tên mic> Headphones --mic`: nghe được giọng mình.
  5. Rút tai nghe giữa lúc `loop`: cli in ra lỗi fault, không treo.
- [ ] **Step 7: Commit** `feat(rust): vỏ WASAPI, lt-cli devices/probe/loop`.

### Task 8: Phiên WebSocket, engine, `TranslationRun`, `lt-cli listen|speak`

**Files:**
- Create: `rust/lt-core/src/net.rs`, `rust/lt-core/src/engine.rs`, `rust/lt-core/src/run.rs`
- Modify: `rust/lt-cli/src/main.rs`

**Interfaces:**
- Consumes: mọi thứ từ Task 1–7.
- Produces (`run.rs`; `lt-app` chỉ dùng những thứ này):
  - ```rust
    #[derive(Debug, Clone, Copy, PartialEq, Eq)]
    pub enum Direction { Listen, Speak }   // log_suffix(): "nghe" | "noi"; key_prefix(): "" | "speak."
    #[derive(Debug, Clone)]
    pub enum Event {
        Status { dir: Direction, text: String },
        Transcript { dir: Direction, kind: TranscriptKind, text: String },
        Ended { dir: Direction, reason: Option<String> },   // chỉ khi TỰ kết thúc
    }
    #[derive(Debug, Clone, PartialEq)]
    pub enum TranscriptKind { Source { language: Option<String> }, Translation }
    ```
  - `TranslationRun::start(dir: Direction, settings: &AppSettings, push_to_talk: Option<(u16 /*vk*/, i32 /*tail_ms*/)>, log_dir: &Path, events: tokio::sync::mpsc::UnboundedSender<Event>) -> Result<TranslationRun, String>`.
    `settings` đã được `apply_to` nếu là chiều nói.
  - `TranslationRun::is_running(&self) -> bool`
  - `TranslationRun::stop(self)`: huỷ, chờ tối đa 5 giây, dọn; không phát `Ended`.

- [ ] **Step 1: `net.rs`.**
  - `LiveSession::open(api_key: &str, setup_json: String) -> Result<(SessionTx, SessionRx), String>`:
    `connect_async(build_url(..))`, gửi `setup_json` dạng Text, rồi `split()`.
  - `SessionTx::send_audio(&mut self, pcm: &[u8]) -> Result<(), String>`
  - `SessionTx::close(&mut self)`: gửi Close `1000 "xong"`, **không chờ** peer; lỗi chỉ ghi log.
  - `SessionRx::next(&mut self, log: &dyn Fn(&str)) -> Option<ServerEvent>`:
    - Text/Binary → `parse`; parse lỗi thì log "Bỏ qua một frame không đọc được: …" rồi đọc tiếp;
    - Close → lưu `close_reason = "{code} {reason}"`, log "Server đóng phiên: …", trả `None`;
    - lỗi → log "WebSocket lỗi khi nhận: …", trả `None`.
  - `SessionRx::close_reason(&self) -> String`
  - Thông điệp lỗi kết nối phải bỏ query string của URL, vì nó chứa key.
- [ ] **Step 2: `engine.rs`.** Port `TranslateEngine.cs` theo spec §5.3:
  - `pub async fn run(settings: AppSettings, source: CaptureSource, sink: StreamPlayer, log: Arc<TranscriptLog>, events: UnboundedSender<Event>, dir: Direction, talk_held: Option<Box<dyn Fn() -> bool + Send>>, tail: Duration, cancel: tokio_util::sync::CancellationToken) -> Option<String>`.
    Trả lý do Fail, hoặc `None` khi bị huỷ.
  - Hằng `FLUSH_AFTER_TALK = 1000ms` và `RESAMPLER_LAG`. Giá trị khởi đầu của `RESAMPLER_LAG` là
    `100ms`, kèm comment `ponytail:` ghi rằng con số chốt ở Step 5 bước 3.
  - Vòng gửi và vòng nhận chạy trong cùng một task bằng `tokio::select!`: không cần `Send` giữa thread
    và không cần khoá cho resume handle.
  - Khi vòng gửi dừng: `tx.close()`, rồi `tokio::time::timeout(2s, drain rx)`. Sau đó đi theo đúng thứ
    tự quyết định ở spec §5.3 bước 2.
  - Log `[{:8.1}s] …`. Transcript: `GỐC  [{lang|?}] …` và `DỊCH …`, đồng thời gửi `Event::Transcript`.
  - Status gửi "Đang dịch" khi mở phiên; "Lỗi: …" khi Fail; "Đã tắt" khi bị huỷ.
- [ ] **Step 3: `run.rs`.**
  - `start`: tìm thiết bị (`Flow::Render` cho capture của chiều nghe, `Flow::Capture` cho chiều nói;
    output luôn `Render`). Không thấy → `not_found_message(dir.key_prefix() + "capture.deviceMatch", ..)`.
  - Chiều nghe có hai tên thiết bị bằng nhau → thông điệp vòng lặp của C# `TranslationRun.Start`.
  - Mở `CaptureSource` và `StreamPlayer`; lỗi → `"Không mở được thiết bị âm thanh.\n\n{e}"`.
  - Tạo `TranscriptLog` với `dir.log_suffix()`, rồi spawn `std::thread` chạy runtime tokio
    current-thread và gọi `engine::run`. Push-to-talk: `talk_held = move || GetAsyncKeyState(vk) & 0x8000 != 0`.
  - Engine tự kết thúc (không do `stop`), hoặc thread panic (bắt bằng `catch_unwind` quanh
    `block_on`), thì gửi `Ended { reason }`.
  - `stop`: `cancel.cancel()`, chờ thread qua channel `done` với `recv_timeout(5s)`, rồi gửi
    `Status "Đã tắt"`.
- [ ] **Step 4: `lt-cli listen|speak [settings.json]`.**
  - Mặc định đọc `settings.json` cạnh exe của cli; có đối số thì dùng đường dẫn đó.
  - Chạy `validate_before_start`; chiều nói thì `apply_to`.
  - In mọi `Event` ra stdout; Enter để dừng; log ghi vào `./logs`.
- [ ] **Step 5: Chạy thật và ghi vào file run** (dùng một `settings.json` thật có key):
  1. `listen` 10 phút, phát một video hội thoại tiếng Anh vào CABLE Input. Phải có ít nhất một dòng
     "xoay sang phiên mới", không có 1008/1011, transcript liền mạch qua lúc xoay.
  2. Đo lưu lượng gửi (đếm byte trong `send_audio`, in mỗi 60 giây): trung bình ≤ 32 000 B/s, và gần 0
     khi không ai nói.
  3. `speak`: giữ F8, nói một câu, nhả phím trước âm cuối. Câu cuối phải ra trọn. Thử `RESAMPLER_LAG`
     100 / 300 / 500 ms, chốt giá trị nhỏ nhất mà câu cuối không bị cụt, ghi số đo vào comment của hằng.
  4. Rút tai nghe khi đang `listen`: in `Ended` với "thiết bị âm thanh đã ngắt…", thoát gọn.
  5. Đặt `apiKey` sai: dừng sau 5 lần thử, log có lý do đóng từ server, và không dòng nào chứa key.
- [ ] **Step 6: Commit** `feat(rust): phiên Gemini Live, engine, TranslationRun, lt-cli listen/speak`.

### Task 9: `lt-app` — màn chính

**Files:**
- Create: `rust/lt-app/Cargo.toml`, `rust/lt-app/src/main.rs`, `rust/lt-app/src/app.rs`,
  `rust/lt-app/src/transcript.rs`
- Modify: `rust/Cargo.toml` (thêm member `lt-app`)

**Interfaces:**
- Consumes: `run::{TranslationRun, Direction, Event, TranscriptKind}`, `settings::*`,
  `settings::writer::patch_device_match`, `audio::{list_names, find, Flow}`, `probe::measure`,
  `device_match::is_current`.
- Produces (`transcript.rs`, dùng ở Task 10 không đổi):
  - `pub struct Line { pub dir: Direction, pub kind: TranscriptKind, pub text: String }`
  - `pub fn push(lines: &mut VecDeque<Line>, dir: Direction, kind: TranscriptKind, fragment: &str)`
  - `pub const MAX_LINES: usize = 500`

- [ ] **Step 1: Test `transcript.rs`:**
  - `manh_cung_loai_cung_chieu_noi_vao_dong_cuoi`: hai mảnh Source `"Today we"` + `" will"` → 1 dòng `"Today we will"`;
  - `doi_loai_thi_sang_dong_moi`: Source rồi Translation → 2 dòng;
  - `doi_chieu_thi_sang_dong_moi`: Listen/Source rồi Speak/Source → 2 dòng;
  - `manh_rong_hoac_trang_bi_bo_qua`: `""` và `"  "` không tạo dòng và không đổi dòng cuối
    (Review Focus 4);
  - `gioi_han_500_dong`: đẩy 501 dòng xen kẽ → `len()==500`, dòng đầu là dòng thứ 2 đã đẩy;
  - `doi_ngon_ngu_nguon_thi_sang_dong_moi`: Source{en} rồi Source{vi} → 2 dòng.
- [ ] **Step 2:** `cargo test -p lt-app` → FAIL; cài đặt `push`; chạy lại → PASS.
- [ ] **Step 3: `main.rs`.**
  - `#![windows_subsystem = "windows"]`.
  - `--probe [match="CABLE Input"] [seconds=12]` → ghi `probe-result.txt` cạnh exe (UTF-8 có BOM, cùng
    nội dung và thông báo "Không tìm thấy… Đang có:" như `Program.RunProbe`), không mở cửa sổ.
  - Không có `--probe` thì chạy `iced::application`, theme tối, tiêu đề `LiveTranslate`.
  - Thư mục settings và log là thư mục của exe. Không có `settings.json` thì tạo nội dung y hệt
    `src/LiveTranslate/settings.json`.
- [ ] **Step 4: `app.rs` — state và update.**
  - State gồm:
    - `config: Result<AppSettings, String>`;
    - mỗi chiều: `run: Option<TranslationRun>`, `status: String`, `error: Option<String>`,
      `devices: [Vec<String>; 2]`;
    - `transcript: VecDeque<Line>`, `transcript_open: bool`;
    - `probe: ProbeState { Idle, Running, Done(String) }`;
    - `screen: Screen { Main, Settings }`.
  - Event từ engine đi vào iced qua `Subscription` đọc `UnboundedReceiver<Event>`.
  - Bật một chiều:
    1. đọc lại file (`settings::load`); lỗi thì gán `error` cho thẻ, dừng;
    2. `validate_before_start`; lỗi thì gán `error`, dừng;
    3. chiều nói không có `speak` thì không làm gì (nút đã mờ);
    4. `TranslationRun::start`; lỗi thì gán `error` (chiều nói thêm câu "…bạn đang bị câm…" của C#
       `ToggleSpeak`).
  - `Event::Ended { reason: Some(r) }`:
    - gán `error` = thông điệp C# `TrayApp.Ended` (chiều nói kèm câu "Bạn đang bị câm…");
    - `run = None`;
    - gọi `window::gain_focus` và `window::request_user_attention(Some(UserAttention::Critical))`;
      nếu cửa sổ đang thu nhỏ thì khôi phục trước.
  - Chọn thiết bị:
    - chiều đó đang chạy thì bỏ qua (ô đã khoá);
    - đọc file → `patch_device_match` → `from_json` (nạp thử) → ghi file → gán `config`;
    - lỗi thì `error` = `"Không đổi được thiết bị, giữ nguyên cấu hình cũ.\n\n{e}"`.
  - Mở ô chọn thiết bị (`pick_list` `on_open`) thì đọc lại `list_names`.
  - Kiểm tra thiết bị: khoá khi chiều nghe chạy; chạy `probe::measure(…, 8s)` trong
    `Task::perform`/`spawn_blocking`; kết quả là văn bản giống hộp thoại C# `CheckDevices`, kể cả 2 dòng
    giải thích.
  - Mở thư mục log: `create_dir_all` rồi `explorer.exe <dir>`.
  - Đóng cửa sổ: `stop()` cả hai chiều rồi thoát.
- [ ] **Step 5: `app.rs` — view theo mockup A** (spec §6):
  - thanh trên cùng có tiêu đề và nút "⚙ Cài đặt";
  - hai thẻ cạnh nhau, mỗi thẻ: tiêu đề `🎧 Dịch nghe → {lang}` / `🎤 Dịch nói → {lang}`, nút Bật/Tắt,
    chấm trạng thái (xanh khi chạy, đỏ khi có `error`, xám còn lại), dòng trạng thái, hai `pick_list`;
  - dải đỏ chứa `error`, có nút ✕ để xoá;
  - nút Bật của thẻ Nói có nhãn `Bật (giữ {key})`; khi chưa có `speak` thì thẻ ghi "chưa cấu hình" và
    nút Bật mờ, nhưng ô Mic vẫn chọn được;
  - dải lỗi cấu hình ở đầu khi `config` là `Err`, có nút "Mở settings.json" (`cmd /c start "" <path>`);
    lúc này khoá các ô chọn thiết bị và nút ⚙;
  - mục "▸ Transcript" gập/mở; khi mở là `scrollable` tự cuộn xuống cuối; dòng Source màu nhạt kèm nhãn
    `[lang]`, dòng Translation màu sáng;
  - hàng nút "Kiểm tra thiết bị" và "Mở thư mục log"; kết quả probe hiện ngay dưới.
- [ ] **Step 6:** `cargo build --release -p lt-app` → không cảnh báo, không lỗi. Chạy exe và soát bằng
  mắt rằng bố cục khớp mockup A.
- [ ] **Step 7: Commit** `feat(rust): lt-app màn chính iced`.

### Task 10: `lt-app` — màn Cài đặt

**Files:**
- Create: `rust/lt-app/src/settings_screen.rs`
- Modify: `rust/lt-app/src/app.rs` (nối `Screen::Settings`)

**Interfaces:**
- Consumes: `settings::{parse_tree, get_ci, from_json}`, `writer::patch` (Task 4, 5).
- Produces:
  - `pub struct Form { pub fields: Vec<(&'static str /*đường dẫn chấm*/, String /*giá trị dạng chữ*/)> }`
  - `pub fn form_from_tree(tree: &serde_json::Value) -> Form`: khoá vắng thì điền giá trị mặc định
    dạng chữ
  - `pub fn changed(before: &Form, after: &Form) -> Result<Vec<(String, serde_json::Value)>, String>`:
    đổi chữ sang kiểu JSON đúng (`bool`, số thực, số nguyên, chuỗi); chữ sai kiểu thì báo lỗi
    `"{đường dẫn}: …"`

- [ ] **Step 1: Test `settings_screen.rs`:**
  - `khong_doi_gi_thi_khong_ghi_gi`: `changed(f, f)` → `Ok(vec![])`;
  - `chi_tra_truong_da_doi`: đổi `apiKey` → đúng 1 cặp `("apiKey", "k2")`;
  - `doi_kieu_dung`: `gate.threshold` `"0.01"` → `0.01` (số); `echoTargetLanguage` `"false"` → `false`;
    `session.rotateAfterSeconds` `"500"` → `500` (số nguyên);
  - `chu_sai_kieu_thi_loi`: `gate.hangoverMs` `"abc"` → `Err` chứa `"gate.hangoverMs"`;
  - `khoa_vang_dien_mac_dinh_nhung_khong_bi_ghi`: tree `{}` → form có `model` = `DEFAULT_MODEL`, và
    `changed` khi không sửa gì → rỗng.
- [ ] **Step 2:** chạy → FAIL; cài đặt; chạy → PASS.
- [ ] **Step 3: View và update.**
  - Mở màn thì đọc lại file rồi `form_from_tree`. File lỗi thì không mở màn (nút ⚙ đã khoá).
  - Có các ô theo spec §6. `apiKey` dùng `text_input(..).secure(!show_key)`, kèm nút "Hiện".
  - Nhóm `speak` bị mờ, kèm dòng "Chọn mic ở thẻ Nói để bật phần này" khi tree không có `speak`.
  - Bấm **Lưu**:
    1. có chiều nào đang chạy → hiện "Đang dịch dở. Tắt cả hai chiều rồi mới lưu cài đặt.", dừng;
    2. `changed` → đọc lại file → `patch` → `from_json` (nạp thử) → ghi file → gán `config` → về màn chính;
    3. lỗi ở bất kỳ bước nào → hiện ngay dưới nút Lưu, không ghi gì.
  - Nút **Huỷ** về màn chính, không ghi gì.
- [ ] **Step 4: Soát tay.**
  - Đổi `apiKey` → file chỉ đổi đúng khoá đó, khoá lạ còn nguyên.
  - Nhập `rotateAfterSeconds` = 600 → hiện lỗi có "540", file không đổi.
- [ ] **Step 5: Commit** `feat(rust): lt-app màn Cài đặt`.

### Task 11: Checklist tay, ghi kết quả, README

**Files:**
- Modify: `docs/superpowers/specs/2026-12-15-live-translate-rust-run.txt`, `README.md` (thêm mục
  "LiveTranslate bản Rust": build, chạy, khác biệt so với bản C#)

- [ ] **Step 1:** `cargo test --manifest-path rust/Cargo.toml` → toàn bộ PASS.
- [ ] **Step 2:** `cargo build --release -p lt-app`; chép `live-translate.exe` cùng `settings.json` **cũ**
  đang dùng với bản C# vào một thư mục. Trong thư mục đó: `cargo` không có sẵn, có dấu cách trong
  đường dẫn.
- [ ] **Step 3: Chạy checklist và ghi từng mục ĐẠT/KHÔNG ĐẠT kèm ghi chú:**
  - spec chiều nói §7, checklist tay bước 1–6;
  - spec chiều nghe §8, các bước chạy thật;
  - các mục thêm ở spec mới §9 (settings cũ chạy được; chọn thiết bị và lưu cài đặt giữ khoá lạ; rút
    tai nghe thì dải đỏ hiện và cửa sổ nổi lên; Kiểm tra thiết bị không làm đơ cửa sổ);
  - `live-translate.exe --probe "CABLE Input (VB-Audio Virtual Cable)" 8` → có `probe-result.txt`,
    không mở cửa sổ.
- [ ] **Step 4:** Mục nào KHÔNG ĐẠT thì sửa trong task sở hữu module đó, rồi chạy lại mục ấy.
- [ ] **Step 5: Commit** `docs: checklist tay LiveTranslate bản Rust, README`.

Sau Task 11, **dừng lại hỏi người dùng** trước khi xoá `src/LiveTranslate`, `tests/LiveTranslate.Tests`
và các mục liên quan trong `VirtualMicTts.sln` cùng README. Đó không thuộc plan này.
