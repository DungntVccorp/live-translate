//! Nối mọi thứ lại: bắt tiếng, lọc, đặt nhịp, gửi, nhận, phát, xoay phiên.
//!
//! Chỗ này CỐ Ý không có quyết định nào của riêng nó — nhịp ở `wire_pacer`, lọc ở `energy_gate`,
//! xoay phiên ở `session_clock`, giao thức ở `protocol`, nối lại ở `reconnect`. Tất cả đã test kín;
//! dây nối thì kiểm bằng chạy thật.

use std::cell::RefCell;
use std::sync::Arc;
use std::time::{Duration, Instant};

use tokio::sync::mpsc::UnboundedSender;
use tokio_util::sync::CancellationToken;

use crate::audio::{CaptureSource, StreamPlayer};
use crate::energy_gate::EnergyGate;
use crate::net::{self, SessionRx, SessionTx};
use crate::protocol::{self, CHUNK_BYTES};
use crate::push_to_talk::{PushToTalkGate, TalkDecision};
use crate::reconnect::{self, ReconnectPolicy, MAX_CONSECUTIVE_FAILURES};
use crate::run::{Direction, Event, TranscriptKind};
use crate::session_clock::SessionClock;
use crate::settings::AppSettings;
use crate::transcript_log::TranscriptLog;
use crate::wire_pacer::WirePacer;

/// Sau đuôi nhả phím, gửi chừng này số 0 đúng nhịp để server trả nốt câu cuối. Đo ở spike chiều
/// nói: ra trọn câu sau ~1,9s; `audioStreamEnd` thì không.
pub const FLUSH_AFTER_TALK: Duration = Duration::from_millis(1000);

/// Trễ từ lúc thu tới lúc tiếng ra khỏi `CaptureSource`, cộng vào đuôi push-to-talk vì phím xét
/// theo giờ thực. Bản C# phải bù 1000 ms cho MediaFoundationResampler; ở đây WASAPI tự đổi tần số
/// và vòng đọc hỏi mỗi 10 ms.
/// ponytail: số ước lượng, chưa đo bằng người thật nói-nhả-phím (checklist tay chiều nói bước 2).
/// Mất chữ cuối câu thì tăng số này.
pub const RESAMPLER_LAG: Duration = Duration::from_millis(100);

const TICK: Duration = Duration::from_millis(10);
const RECEIVE_DRAIN: Duration = Duration::from_secs(2);
/// Gửi frame Close mà mạng đứng (TCP nửa mở, WiFi chuyển trạm) thì không chờ quá chừng này.
const CLOSE_TIMEOUT: Duration = Duration::from_millis(500);
const QUOTA_MESSAGE: &str = "hết quota, đã dừng. Kiểm tra hạn mức của API key.";

/// Trạng thái hai vòng gửi/nhận cùng chạm. Cả hai chạy trong CÙNG một task (`select!`), nên
/// RefCell đủ — miễn là không giữ borrow qua `.await`.
struct Shared {
    clock: SessionClock,
    policy: ReconnectPolicy,
    resume_handle: Option<String>,
    /// Lưu lượng gửi lên, ghi log mỗi 60 giây (sống qua các lần xoay phiên): bằng chứng rẻ nhất
    /// rằng cổng im lặng và nhịp gửi đang làm việc (≤ 32 000 B/s, gần 0 khi không ai nói).
    window_start: Duration,
    window_bytes: usize,
}

struct Ctx<'a> {
    source: &'a CaptureSource,
    sink: &'a StreamPlayer,
    log: &'a TranscriptLog,
    events: &'a UnboundedSender<Event>,
    dir: Direction,
    started: Instant,
}

impl Ctx<'_> {
    fn now(&self) -> Duration {
        self.started.elapsed()
    }

    fn log(&self, text: &str) {
        self.log.line(&format!("[{:8.1}s] {text}", self.now().as_secs_f64()));
    }

    fn status(&self, text: &str) {
        let _ = self.events.send(Event::Status { dir: self.dir, text: text.to_owned() });
    }

    fn fail(&self, text: &str) -> Option<String> {
        self.log(text);
        self.status(&format!("Lỗi: {text}"));
        Some(text.to_owned())
    }

    fn device_fault(&self) -> Option<String> {
        self.source.fault().or_else(|| self.sink.fault())
    }
}

/// Chạy tới khi bị huỷ (trả None) hoặc tự dừng (trả lý do). `talk_held` = None: gửi liên tục
/// (chiều nghe); khác None: chỉ gửi trong lượt nói (chiều nói), đuôi = `tail`.
#[allow(clippy::too_many_arguments)]
pub async fn run(
    settings: AppSettings,
    source: CaptureSource,
    sink: StreamPlayer,
    log: Arc<TranscriptLog>,
    events: UnboundedSender<Event>,
    dir: Direction,
    talk_held: Option<Box<dyn Fn() -> bool + Send>>,
    tail: Duration,
    cancel: CancellationToken,
) -> Option<String> {
    let ctx = Ctx { source: &source, sink: &sink, log: &log, events: &events, dir, started: Instant::now() };
    let shared = RefCell::new(Shared {
        clock: SessionClock::new(Duration::from_secs(settings.rotate_after_seconds.max(1) as u64)),
        policy: ReconnectPolicy::new(),
        resume_handle: None,
        window_start: Duration::ZERO,
        window_bytes: 0,
    });
    let mut gate = EnergyGate::new(settings.gate_threshold, Duration::from_millis(settings.gate_hangover_ms.max(0) as u64));
    let mut pacer = WirePacer::new();
    // Tạo MỘT lần ngoài vòng phiên: giữ phím qua mốc xoay phiên vẫn là cùng một lượt nói.
    let mut ptt = talk_held.as_ref().map(|_| PushToTalkGate::new(tail + RESAMPLER_LAG, FLUSH_AFTER_TALK));

    ctx.log(&format!("bắt {} → phát {}", source.device_name(), sink.device_name()));

    loop {
        if cancel.is_cancelled() {
            break;
        }
        let setup = protocol::setup(
            &settings.model,
            &settings.target_language_code,
            settings.echo_target_language,
            shared.borrow().resume_handle.as_deref(),
        );
        let opened = tokio::select! {
            r = net::open(&settings.api_key, setup) => r,
            _ = cancel.cancelled() => break,
        };
        let (mut tx, mut rx) = match opened {
            Ok(pair) => pair,
            Err(e) => {
                let retry = shared.borrow_mut().policy.should_retry(&e);
                if !retry {
                    return ctx.fail(&format!("không mở được phiên: {e}"));
                }
                ctx.log(&format!("mở phiên hỏng, thử lại: {e}"));
                if sleep_or_cancel(reconnect::backoff(shared.borrow().policy.consecutive_failures()), &cancel).await {
                    break;
                }
                continue;
            }
        };

        shared.borrow_mut().clock.session_opened(ctx.now());
        ctx.status("Đang dịch");

        let receive_ended = tokio::select! {
            _ = pump_send(&ctx, &mut tx, &shared, &mut gate, &mut pacer, ptt.as_mut(), talk_held.as_deref()) => false,
            _ = pump_receive(&ctx, &mut rx, &shared) => true,
            // Người dùng bấm Tắt: thoát NGAY, không đóng phiên cho tử tế, không chờ vòng nhận —
            // như bản C# (OperationCanceledException nhảy thẳng ra ngoài). Drop của TranslationRun
            // đang chặn thread UI chờ chỗ này, và nguồn/đích chỉ được trả khi engine trả về.
            _ = cancel.cancelled() => break,
        };

        // Server đã đóng (vòng nhận thấy Close) thì không còn gì để đóng: tungstenite tự trả lời.
        // Còn lại: đóng TRƯỚC, chờ vòng nhận SAU — xem `SessionTx::close`.
        if !receive_ended {
            if tokio::time::timeout(CLOSE_TIMEOUT, tx.close(&|l| ctx.log(l))).await.is_err() {
                ctx.log("gửi frame đóng quá 500 ms, bỏ qua");
            }
            // Hết 2 giây mà vòng nhận chưa dứt (server im) cũng KHÔNG được giết buổi họp: bỏ nó lại
            // rồi đi tiếp. Đường này chạy ở MỖI lần xoay phiên.
            if tokio::time::timeout(RECEIVE_DRAIN, pump_receive(&ctx, &mut rx, &shared)).await.is_err() {
                ctx.log("vòng nhận không dứt gọn sau 2 giây");
            }
        }
        let reason = rx.close_reason().to_owned();
        drop((tx, rx));

        if cancel.is_cancelled() {
            break;
        }
        // Thiết bị chết thì xoay phiên hay nối lại đều vô nghĩa. Phải dừng và nói ra.
        if let Some(fault) = ctx.device_fault() {
            return ctx.fail(&format!("thiết bị âm thanh đã ngắt: {fault}"));
        }
        // Hỏi luật chí mạng TRƯỚC xoay phiên: một close 1011 rơi đúng lúc cờ goAway đang bật không
        // được bị nhánh xoay phiên nuốt mất.
        if ReconnectPolicy::is_fatal(&reason) {
            return ctx.fail(QUOTA_MESSAGE);
        }
        if shared.borrow().clock.should_rotate(ctx.now()) {
            ctx.log("xoay sang phiên mới");
            continue;
        }
        let retry = shared.borrow_mut().policy.should_retry(&reason);
        if !retry {
            return ctx.fail(&format!("nối lại thất bại {MAX_CONSECUTIVE_FAILURES} lần liên tiếp, đã dừng."));
        }
        ctx.log(&format!("phiên đứt ({reason}), nối lại"));
        if sleep_or_cancel(reconnect::backoff(shared.borrow().policy.consecutive_failures()), &cancel).await {
            break;
        }
    }

    // "Đã tắt" do TranslationRun báo khi dọn xong, không báo hai lần.
    None
}

/// true = bị huỷ trong lúc chờ.
async fn sleep_or_cancel(d: Duration, cancel: &CancellationToken) -> bool {
    tokio::select! {
        _ = tokio::time::sleep(d) => false,
        _ = cancel.cancelled() => true,
    }
}

async fn pump_send(
    ctx: &Ctx<'_>,
    tx: &mut SessionTx,
    shared: &RefCell<Shared>,
    gate: &mut EnergyGate,
    pacer: &mut WirePacer,
    mut ptt: Option<&mut PushToTalkGate>,
    talk_held: Option<&(dyn Fn() -> bool + Send)>,
) {
    let mut chunk = [0u8; CHUNK_BYTES];
    loop {
        {
            let mut st = shared.borrow_mut();
            let secs = (ctx.now() - st.window_start).as_secs_f64();
            if secs >= 60.0 {
                ctx.log(&format!("gửi lên {:.0} B/s trung bình {secs:.0}s qua", st.window_bytes as f64 / secs));
                st.window_start = ctx.now();
                st.window_bytes = 0;
            }
        }
        if shared.borrow().clock.should_rotate(ctx.now()) || ctx.device_fault().is_some() {
            return;
        }
        // Đồng hồ thực, KHÔNG phải mức đầy của buffer: không bao giờ gửi nhanh hơn real-time.
        if !pacer.may_produce(ctx.now()) {
            tokio::time::sleep(TICK).await;
            continue;
        }
        let n = ctx.source.read(&mut chunk);
        if n == 0 {
            tokio::time::sleep(TICK).await;
            continue;
        }
        // Ghi nhận đã sản xuất dù có gửi hay không: byte bị cổng chặn vẫn tiêu thụ thời gian thực.
        pacer.produced(n);

        // Hỏi phím SAU khi đã đọc: không giữ phím vẫn phải đọc, không thì buffer tích tiếng cũ.
        let mut flush = false;
        if let (Some(ptt), Some(held)) = (ptt.as_deref_mut(), talk_held) {
            match ptt.next(held(), ctx.now()) {
                TalkDecision::Drop => {
                    ctx.source.discard_backlog();
                    continue;
                }
                TalkDecision::EndTurn => {
                    ctx.source.discard_backlog();
                    ctx.log("nhả phím — hết lượt");
                    continue;
                }
                TalkDecision::Flush => {
                    // Im lặng THẬT, không lọt tiếng mic nào sau khi nhả phím; bỏ qua cổng.
                    chunk[..n].fill(0);
                    flush = true;
                }
                TalkDecision::Send => {}
            }
        }

        if !flush && !gate.should_send(&chunk[..n], ctx.now()) {
            continue;
        }
        if let Err(e) = tx.send_audio(&chunk[..n]).await {
            ctx.log(&format!("gửi hỏng: {e}"));
            return;
        }
        shared.borrow_mut().window_bytes += n;
    }
}

async fn pump_receive(ctx: &Ctx<'_>, rx: &mut SessionRx, shared: &RefCell<Shared>) {
    let log = |l: &str| ctx.log(l);
    while let Some(ev) = rx.next(&log).await {
        if ev.setup_complete {
            // Xoá bộ đếm hỏng Ở ĐÂY chứ không phải lúc bắt tay xong: setupComplete mới chứng minh
            // server CHẤP NHẬN cấu hình. Xoá sớm thì lỗi 1007 dai dẳng làm app nối lại vô hạn.
            shared.borrow_mut().policy.reset();
            ctx.log("phiên sẵn sàng");
        }
        if let Some(left) = &ev.go_away_time_left {
            ctx.log(&format!("goAway (timeLeft={left}) — xoay phiên sớm"));
            shared.borrow_mut().clock.go_away_received();
        }
        if let Some(handle) = ev.resumption_handle {
            shared.borrow_mut().resume_handle = Some(handle);
        }
        if let Some(audio) = &ev.audio {
            ctx.sink.write(audio);
        }
        if let Some(text) = ev.input_transcript {
            ctx.log(&format!("GỐC  [{}] {text}", ev.input_language.as_deref().unwrap_or("?")));
            let _ = ctx.events.send(Event::Transcript {
                dir: ctx.dir,
                kind: TranscriptKind::Source { language: ev.input_language.clone() },
                text,
            });
        }
        if let Some(text) = ev.output_transcript {
            ctx.log(&format!("DỊCH {text}"));
            let _ = ctx.events.send(Event::Transcript { dir: ctx.dir, kind: TranscriptKind::Translation, text });
        }
    }
}
