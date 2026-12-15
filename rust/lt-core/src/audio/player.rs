//! Một luồng phát sống suốt buổi, được bơm liên tục bằng PCM 24 kHz mono từ API.
//!
//! Audio về là một dòng chảy không có điểm cuối (đo được: model stream 96,8% đồng hồ thực kể cả
//! khi không ai nói). Hết dữ liệu thì phát im lặng, KHÔNG kết thúc luồng: khoảng hở 0,83s lúc
//! xoay phiên không được làm mất tiếng cả buổi.

use std::collections::VecDeque;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{mpsc, Arc, Mutex};
use std::thread::JoinHandle;
use std::time::Duration;

use super::{com_init, push_capped, upmix_mono_i16, Device, Flow};
use crate::protocol::BACK_RATE;

/// 30 giây tồn đọng tối đa. Quá thì bỏ mẫu cũ — thà mất tiếng còn hơn trễ dồn.
const BUFFER_BYTES: usize = 30 * BACK_RATE as usize * 2;

/// 100 ms bộ đệm thiết bị, như WasapiOut(latency 100) của bản C#.
const DEVICE_BUFFER_HNS: i64 = 1_000_000;
const POLL: Duration = Duration::from_millis(10);

struct Shared {
    buf: Mutex<VecDeque<u8>>,
    fault: Mutex<Option<String>>,
    stop: AtomicBool,
}

pub struct StreamPlayer {
    name: String,
    shared: Arc<Shared>,
    thread: Option<JoinHandle<()>>,
}

impl StreamPlayer {
    pub fn start(device: Device) -> Result<Self, String> {
        if device.flow() != Flow::Render {
            return Err(format!("\"{}\" không phải thiết bị phát.", device.name()));
        }
        let shared = Arc::new(Shared {
            buf: Mutex::new(VecDeque::new()),
            fault: Mutex::new(None),
            stop: AtomicBool::new(false),
        });
        let (ready_tx, ready_rx) = mpsc::channel();
        let name = device.name().to_owned();
        let thread_shared = shared.clone();
        let thread = std::thread::Builder::new()
            .name(format!("player {name}"))
            .spawn(move || run(device, thread_shared, ready_tx))
            .map_err(|e| e.to_string())?;

        match ready_rx.recv() {
            Ok(Ok(())) => Ok(Self { name, shared, thread: Some(thread) }),
            Ok(Err(e)) => {
                let _ = thread.join();
                Err(e)
            }
            Err(_) => Err("Thread phát tiếng chết khi đang mở thiết bị.".into()),
        }
    }

    pub fn device_name(&self) -> &str {
        &self.name
    }

    /// PCM i16 LE mono 24 kHz.
    pub fn write(&self, pcm24k: &[u8]) {
        push_capped(&mut self.shared.buf.lock().unwrap(), pcm24k, BUFFER_BYTES);
    }

    /// Rút tai nghe giữa cuộc họp: luồng phát chết ở đây chứ không ở chỗ đang write.
    pub fn fault(&self) -> Option<String> {
        self.shared.fault.lock().unwrap().clone()
    }
}

impl Drop for StreamPlayer {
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
        let dev = device.open().map_err(wasapi::WasapiError::DeviceNotFound)?;
        let mut client = dev.get_iaudioclient()?;
        // Đủ số kênh của mix, mono tự nhân bản ra từng kênh (xem `upmix_mono_i16`); WASAPI chỉ
        // đổi tần số và định dạng mẫu.
        let channels = client.get_mixformat()?.get_nchannels() as usize;
        let format = wasapi::WaveFormat::new(16, 16, wasapi::SampleType::Int, BACK_RATE as usize, channels, None);
        let mode = wasapi::StreamMode::PollingShared { autoconvert: true, buffer_duration_hns: DEVICE_BUFFER_HNS };
        client.initialize_client(&format, wasapi::Direction::Render, mode, None)?;
        let render = client.get_audiorenderclient()?;
        client.start_stream()?;
        Ok((client, render, channels))
    })();

    let (client, render, channels) = match opened {
        Ok(v) => {
            let _ = ready.send(Ok(()));
            v
        }
        Err(e) => {
            let _ = ready.send(Err(format!("Không mở được \"{}\": {e}", device.name())));
            return;
        }
    };

    let mut chunk = Vec::new();
    while !shared.stop.load(Ordering::SeqCst) {
        let step = (|| -> Result<(), wasapi::WasapiError> {
            let frames = client.get_available_space_in_frames()? as usize;
            if frames == 0 {
                return Ok(());
            }
            chunk.clear();
            {
                let mut buf = shared.buf.lock().unwrap();
                let n = buf.len().min(frames * 2) & !1;
                chunk.extend(buf.drain(..n));
            }
            // Thiếu dữ liệu thì điền im lặng, không dừng luồng.
            chunk.resize(frames * 2, 0);
            render.write_to_device(&upmix_mono_i16(&chunk, channels), None)
        })();
        if let Err(e) = step {
            *shared.fault.lock().unwrap() = Some(e.to_string());
            break;
        }
        std::thread::sleep(POLL);
    }
    let _ = client.stop_stream();
}
