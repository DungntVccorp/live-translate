//! Đếm byte loopback và biên độ đỉnh trên một endpoint trong vài giây.
//!
//! Công cụ chẩn đoán rẻ nhất cho mọi báo lỗi "không nghe thấy gì": tách bạch "không có tiếng
//! vào" với "có tiếng vào mà không dịch được". Đọc ở MIX FORMAT thật của thiết bị (không
//! autoconvert) để báo đúng cái thiết bị đang chảy.

use std::time::{Duration, Instant};

use super::{com_init, Device, Flow};

#[derive(Debug, Clone)]
pub struct ProbeResult {
    pub device_name: String,
    pub format: String,
    pub bytes: u64,
    pub peak: f32,
}

pub fn measure(device: Device, duration: Duration) -> Result<ProbeResult, String> {
    if device.flow() != Flow::Render {
        return Err(format!("\"{}\" không phải thiết bị phát.", device.name()));
    }
    // Thread riêng: không đụng tới apartment COM của thread gọi (xem `audio::active`).
    std::thread::scope(|s| s.spawn(|| measure_here(&device, duration)).join())
        .unwrap_or_else(|_| Err("đo thiết bị bị panic".into()))
}

fn measure_here(device: &Device, duration: Duration) -> Result<ProbeResult, String> {
    com_init();
    let run = || -> Result<ProbeResult, wasapi::WasapiError> {
        let dev = device.open().map_err(wasapi::WasapiError::DeviceNotFound)?;
        let mut client = dev.get_iaudioclient()?;
        let mix = client.get_mixformat()?;
        let is_float32 = mix.get_bitspersample() == 32 && matches!(mix.get_subformat(), Ok(wasapi::SampleType::Float));
        let format = format!(
            "{} Hz, {} kênh, {} bit {}",
            mix.get_samplespersec(),
            mix.get_nchannels(),
            mix.get_bitspersample(),
            if is_float32 { "float" } else { "int" }
        );
        let mode = wasapi::StreamMode::PollingShared { autoconvert: false, buffer_duration_hns: 2_000_000 };
        client.initialize_client(&mix, wasapi::Direction::Capture, mode, None)?;
        let capture = client.get_audiocaptureclient()?;

        let mut data = std::collections::VecDeque::new();
        let (mut bytes, mut peak) = (0u64, 0f32);
        client.start_stream()?;
        let started = Instant::now();
        while started.elapsed() < duration {
            std::thread::sleep(Duration::from_millis(10));
            while capture.get_next_packet_size()?.unwrap_or(0) > 0 {
                capture.read_from_device_to_deque(&mut data)?;
            }
            bytes += data.len() as u64;
            if is_float32 {
                let raw: Vec<u8> = data.drain(..).collect();
                for s in raw.chunks_exact(4) {
                    peak = peak.max(f32::from_le_bytes([s[0], s[1], s[2], s[3]]).abs());
                }
            }
            data.clear();
        }
        client.stop_stream()?;
        Ok(ProbeResult { device_name: device.name().to_owned(), format, bytes, peak })
    };
    run().map_err(|e| e.to_string())
}

impl ProbeResult {
    /// Bốn dòng như `Program.WriteProbeResult` của bản C#.
    pub fn report(&self, seconds: u64) -> String {
        format!(
            "Thiết bị     : {}\nĐịnh dạng    : {}\nByte bắt được: {} trong {seconds}s\nBiên độ đỉnh : {:.4}\n",
            self.device_name, self.format, self.bytes, self.peak
        )
    }
}
