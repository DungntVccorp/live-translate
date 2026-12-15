//! Bắt âm thanh, ra PCM 16-bit mono 16 kHz cho đường gửi lên API. Hai chế độ: loopback — bắt
//! mọi thứ đang render ra một endpoint PHÁT (chiều nghe); hoặc thu thẳng từ endpoint THU (mic).

use std::collections::VecDeque;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{mpsc, Arc, Mutex};
use std::thread::JoinHandle;
use std::time::Duration;

use super::{com_init, push_capped, Device, Flow};
use crate::protocol::WIRE_RATE;

/// 10 giây. Hở khi xoay phiên đo được 0,83s; trong lúc hở capture vẫn bơm vào đây còn pacer vẫn
/// cộng ngân sách — nhờ vậy phần tồn đọng được gửi nốt thay vì mất.
const BUFFER_BYTES: usize = 10 * WIRE_RATE as usize * 2;

/// 200 ms bộ đệm thiết bị; vòng đọc hỏi mỗi 10 ms.
const DEVICE_BUFFER_HNS: i64 = 2_000_000;
const POLL: Duration = Duration::from_millis(10);

struct Shared {
    buf: Mutex<VecDeque<u8>>,
    fault: Mutex<Option<String>>,
    stop: AtomicBool,
}

pub struct CaptureSource {
    name: String,
    shared: Arc<Shared>,
    thread: Option<JoinHandle<()>>,
}

impl CaptureSource {
    /// `loopback = true`: `device` là endpoint PHÁT, bắt cái đang phát ra nó.
    pub fn start(device: Device, loopback: bool) -> Result<Self, String> {
        let expected = if loopback { Flow::Render } else { Flow::Capture };
        if device.flow() != expected {
            return Err(format!("\"{}\" không phải thiết bị {}.", device.name(), if loopback { "phát" } else { "thu" }));
        }

        let shared = Arc::new(Shared {
            buf: Mutex::new(VecDeque::with_capacity(BUFFER_BYTES)),
            fault: Mutex::new(None),
            stop: AtomicBool::new(false),
        });
        let (ready_tx, ready_rx) = mpsc::channel();
        let name = device.name().to_owned();
        let thread_shared = shared.clone();
        let thread = std::thread::Builder::new()
            .name(format!("capture {name}"))
            .spawn(move || run(device, thread_shared, ready_tx))
            .map_err(|e| e.to_string())?;

        // Lỗi mở thiết bị (đang bận, vừa bị rút) phải trả về NGAY cho người bấm Bật.
        match ready_rx.recv() {
            Ok(Ok(())) => Ok(Self { name, shared, thread: Some(thread) }),
            Ok(Err(e)) => {
                let _ = thread.join();
                Err(e)
            }
            Err(_) => Err("Thread bắt tiếng chết khi đang mở thiết bị.".into()),
        }
    }

    pub fn device_name(&self) -> &str {
        &self.name
    }

    /// Đọc tối đa `out.len()` byte (làm tròn xuống số chẵn). 0 = "chưa có gì", KHÔNG phải hết luồng.
    pub fn read(&self, out: &mut [u8]) -> usize {
        let mut buf = self.shared.buf.lock().unwrap();
        let n = buf.len().min(out.len()) & !1;
        for (dst, src) in out[..n].iter_mut().zip(buf.drain(..n)) {
            *dst = src;
        }
        n
    }

    /// Bỏ mọi tiếng đã thu mà chưa đọc. Chiều nói gọi khi không giữ phím, để lần nhấn sau không
    /// gửi đi câu lẩm bẩm của mấy giây trước.
    pub fn discard_backlog(&self) {
        self.shared.buf.lock().unwrap().clear();
    }

    /// Thiết bị đã chết giữa chừng (rút ra, tắt driver: AUDCLNT_E_DEVICE_INVALIDATED).
    pub fn fault(&self) -> Option<String> {
        self.shared.fault.lock().unwrap().clone()
    }
}

impl Drop for CaptureSource {
    fn drop(&mut self) {
        self.shared.stop.store(true, Ordering::SeqCst);
        if let Some(t) = self.thread.take() {
            let _ = t.join();
        }
    }
}

fn run(device: Device, shared: Arc<Shared>, ready: mpsc::Sender<Result<(), String>>) {
    com_init();
    let opened = (|| -> Result<_, wasapi::WasapiError> {
        let dev = device.open().map_err(|e| wasapi::WasapiError::DeviceNotFound(e))?;
        let mut client = dev.get_iaudioclient()?;
        let format = wasapi::WaveFormat::new(16, 16, wasapi::SampleType::Int, WIRE_RATE as usize, 1, None);
        let mode = wasapi::StreamMode::PollingShared { autoconvert: true, buffer_duration_hns: DEVICE_BUFFER_HNS };
        // Client mở trên thiết bị PHÁT + hướng Capture = loopback (wasapi tự gắn cờ LOOPBACK).
        client.initialize_client(&format, wasapi::Direction::Capture, mode, None)?;
        let capture = client.get_audiocaptureclient()?;
        client.start_stream()?;
        Ok((client, capture))
    })();

    let (client, capture) = match opened {
        Ok(v) => {
            let _ = ready.send(Ok(()));
            v
        }
        Err(e) => {
            let _ = ready.send(Err(format!("Không mở được \"{}\": {e}", device.name())));
            return;
        }
    };

    let mut local = VecDeque::new();
    while !shared.stop.load(Ordering::SeqCst) {
        std::thread::sleep(POLL);
        let step = (|| -> Result<(), wasapi::WasapiError> {
            while capture.get_next_packet_size()?.unwrap_or(0) > 0 {
                capture.read_from_device_to_deque(&mut local)?;
            }
            Ok(())
        })();
        if !local.is_empty() {
            let (a, b) = local.as_slices();
            let mut buf = shared.buf.lock().unwrap();
            push_capped(&mut buf, a, BUFFER_BYTES);
            push_capped(&mut buf, b, BUFFER_BYTES);
            local.clear();
        }
        if let Err(e) = step {
            // Lỗi thiết bị KHÔNG được im lặng: engine hỏi fault() và dừng kèm lý do.
            *shared.fault.lock().unwrap() = Some(e.to_string());
            break;
        }
    }
    let _ = client.stop_stream();
}
