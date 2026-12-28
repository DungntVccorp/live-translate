//! Vòng đời của MỘT chiều dịch: mượn thiết bị, chạy engine trên thread riêng, trả lại. Hai
//! instance — chiều nghe và chiều nói — bật, tắt và tự chết độc lập với nhau.

use std::path::Path;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{mpsc, Arc};
use std::thread::JoinHandle;
use std::time::Duration;

use tokio::sync::mpsc::UnboundedSender;
use tokio_util::sync::CancellationToken;

use crate::audio::{self, CaptureSource, Flow, StreamPlayer};
use crate::engine;
use crate::settings::AppSettings;
use crate::transcript_log::TranscriptLog;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum Direction {
    Listen,
    Speak,
}

impl Direction {
    /// Hậu tố file transcript.
    pub fn log_suffix(self) -> &'static str {
        match self {
            Direction::Listen => "nghe",
            Direction::Speak => "noi",
        }
    }

    /// Tiền tố khoá cấu hình trong thông điệp lỗi.
    pub fn key_prefix(self) -> &'static str {
        match self {
            Direction::Listen => "",
            Direction::Speak => "speak.",
        }
    }
}

#[derive(Debug, Clone, PartialEq)]
pub enum TranscriptKind {
    Source { language: Option<String> },
    Translation,
}

#[derive(Debug, Clone)]
pub enum Event {
    Status { dir: Direction, text: String },
    Transcript { dir: Direction, kind: TranscriptKind, text: String },
    /// Chỉ khi chiều này TỰ kết thúc (không phải do `stop`). `reason` là lý do hỏng.
    Ended { dir: Direction, reason: Option<String> },
}

/// Engine đang ở trong await mạng thì không nên treo cả UI vì nó.
const STOP_TIMEOUT: Duration = Duration::from_secs(5);

pub struct TranslationRun {
    dir: Direction,
    cancel: CancellationToken,
    user_stopped: Arc<AtomicBool>,
    done: mpsc::Receiver<()>,
    thread: Option<JoinHandle<()>>,
    events: UnboundedSender<Event>,
}

impl TranslationRun {
    /// `settings` đã `apply_to` nếu là chiều nói. KHÔNG tự kiểm cấu hình: người gọi chạy
    /// `validate_before_start` trước. Lỗi trả về là thông điệp cho người dùng.
    pub fn start(
        dir: Direction,
        settings: &AppSettings,
        push_to_talk: Option<(u16, i32)>,
        log_dir: &Path,
        events: UnboundedSender<Event>,
    ) -> Result<Self, String> {
        let prefix = dir.key_prefix();
        // Chiều nghe bắt loopback, tức là bắt cái đang PHÁT ra một endpoint; chiều nói thu mic.
        let capture_flow = if dir == Direction::Listen { Flow::Render } else { Flow::Capture };
        let capture = find(capture_flow, &format!("{prefix}capture.deviceMatch"), &settings.capture_device_match)?;
        let output = find(Flow::Render, &format!("{prefix}output.deviceMatch"), &settings.output_device_match)?;

        // Phép kiểm THẬT: hai chuỗi khác nhau vẫn có thể phân giải về cùng một thiết bị, và khi đó
        // bản dịch tự quay vào đầu vào thành vòng lặp. Chiều nói thu từ danh sách THU nên không trùng.
        if dir == Direction::Listen && capture.name() == output.name() {
            return Err(format!(
                "Cả hai chuỗi khớp đều trỏ về \"{}\".\n\nBản dịch sẽ bị bắt lại rồi dịch tiếp, thành vòng lặp vô hạn. \
                 Sửa capture.deviceMatch hoặc output.deviceMatch trong settings.json.",
                capture.name()
            ));
        }

        let opened = (|| {
            let source = CaptureSource::start(capture, dir == Direction::Listen)?;
            let sink = StreamPlayer::start(output)?;
            Ok::<_, String>((source, sink))
        })();
        let (source, sink) = opened.map_err(|e| format!("Không mở được thiết bị âm thanh.\n\n{e}"))?;

        let now = chrono::Local::now().naive_local();
        let log = TranscriptLog::create(log_dir, now, Some(dir.log_suffix()))
            .map_err(|e| format!("Không tạo được file log trong {}.\n\n{e}", log_dir.display()))?;

        let cancel = CancellationToken::new();
        let user_stopped = Arc::new(AtomicBool::new(false));
        let (done_tx, done) = mpsc::channel();

        let talk_held: Option<Box<dyn Fn() -> bool + Send>> =
            push_to_talk.map(|(vk, _)| Box::new(move || key_down(vk)) as Box<dyn Fn() -> bool + Send>);
        let tail = Duration::from_millis(push_to_talk.map_or(0, |(_, ms)| ms.max(0) as u64));

        let thread = {
            let (settings, events, cancel, user_stopped) = (settings.clone(), events.clone(), cancel.clone(), user_stopped.clone());
            std::thread::Builder::new()
                .name(format!("engine {}", dir.log_suffix()))
                .spawn(move || {
                    let outcome = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
                        let rt = tokio::runtime::Builder::new_current_thread().enable_all().build()?;
                        Ok::<_, std::io::Error>(rt.block_on(engine::run(
                            settings, source, sink, Arc::new(log), events.clone(), dir, talk_held, tail, cancel,
                        )))
                    }));
                    let reason = match outcome {
                        Ok(Ok(reason)) => reason,
                        Ok(Err(e)) => Some(format!("không dựng được runtime: {e}")),
                        Err(panic) => Some(format!("lỗi nội bộ: {}", panic_text(&panic))),
                    };
                    // Engine có thể tự dừng mà KHÔNG ai bấm nút (hết quota, nối lại thất bại, thiết
                    // bị ngắt). Không báo ra thì nút vẫn ghi "Tắt" trong khi đã chết.
                    if !user_stopped.load(Ordering::SeqCst) {
                        let _ = events.send(Event::Ended { dir, reason });
                    }
                    let _ = done_tx.send(());
                })
                .map_err(|e| e.to_string())?
        };

        let _ = events.send(Event::Status { dir, text: "Đang dịch".into() });
        Ok(Self { dir, cancel, user_stopped, done, thread: Some(thread), events })
    }

    pub fn is_running(&self) -> bool {
        self.thread.as_ref().is_some_and(|t| !t.is_finished())
    }

    /// Huỷ, chờ tối đa 5 giây, dọn. Không phát `Ended`.
    pub fn stop(self) {
        drop(self);
    }
}

impl Drop for TranslationRun {
    fn drop(&mut self) {
        self.user_stopped.store(true, Ordering::SeqCst);
        self.cancel.cancel();
        let _ = self.done.recv_timeout(STOP_TIMEOUT);
        if let Some(t) = self.thread.take() {
            if t.is_finished() {
                let _ = t.join();
            }
            // Chưa xong sau 5 giây: bỏ thread lại (nó tự kết thúc khi await mạng trả về).
        }
        let _ = self.events.send(Event::Status { dir: self.dir, text: "Đã tắt".into() });
    }
}

fn find(flow: Flow, key: &str, pattern: &str) -> Result<audio::Device, String> {
    audio::find(flow, pattern).map_err(|e| match e {
        audio::FindError::NotFound { available } => audio::not_found_message(key, pattern, &available),
        audio::FindError::Os(e) => format!("Không liệt kê được thiết bị âm thanh.\n\n{e}"),
    })
}

fn panic_text(panic: &Box<dyn std::any::Any + Send>) -> String {
    panic
        .downcast_ref::<&str>()
        .map(|s| s.to_string())
        .or_else(|| panic.downcast_ref::<String>().cloned())
        .unwrap_or_else(|| "panic".into())
}

#[link(name = "user32")]
extern "system" {
    fn GetAsyncKeyState(vkey: i32) -> i16;
}

/// Phím có đang bị giữ không, hỏi thẳng trạng thái bàn phím vật lý. Gọi được từ thread bất kỳ,
/// không cần message loop. Đổi lại phím KHÔNG bị nuốt: nó vẫn tới app đang focus.
fn key_down(vk: u16) -> bool {
    // Bit cao = đang giữ. Bit thấp ("đã nhấn từ lần hỏi trước") không đáng tin, bỏ qua.
    unsafe { GetAsyncKeyState(vk as i32) as u16 & 0x8000 != 0 }
}
