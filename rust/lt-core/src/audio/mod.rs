//! Vỏ WASAPI mỏng: tìm thiết bị theo tên, bắt tiếng (loopback hoặc mic), phát tiếng, đo thử.
//!
//! Không unit-test: chạm phần cứng. Kiểm bằng `lt-cli devices|probe|loop` (Task 7) và chạy thật.
//!
//! Đổi định dạng và tần số mẫu do CHÍNH WASAPI làm (`autoconvert` của chế độ shared:
//! AUTOCONVERTPCM + SRC_DEFAULT_QUALITY), không qua resampler riêng. Bản C# phải bù ~1s trễ
//! của MediaFoundationResampler; ở đây không có khối 1 giây nào cả.
//!
//! `Device` chỉ mang tên + id (String) chứ không mang con trỏ COM, để gửi được sang thread khác:
//! mỗi thread tự mở lại thiết bị theo id trong apartment COM của chính nó.

pub mod capture;
pub mod player;
pub mod probe;

pub use capture::CaptureSource;
pub use player::StreamPlayer;

use std::collections::VecDeque;

use crate::device_match;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Flow {
    /// Thiết bị PHÁT (loa, tai nghe, CABLE Input). Chiều nghe bắt loopback trên loại này.
    Render,
    /// Thiết bị THU (mic).
    Capture,
}

impl Flow {
    fn direction(self) -> wasapi::Direction {
        match self {
            Flow::Render => wasapi::Direction::Render,
            Flow::Capture => wasapi::Direction::Capture,
        }
    }
}

#[derive(Debug, Clone)]
pub struct Device {
    name: String,
    id: String,
    flow: Flow,
}

impl Device {
    pub fn name(&self) -> &str {
        &self.name
    }

    pub fn flow(&self) -> Flow {
        self.flow
    }

    /// Mở lại trong thread hiện tại. Gọi `com_init()` trước.
    fn open(&self) -> Result<wasapi::Device, String> {
        wasapi::DeviceEnumerator::new()
            .and_then(|e| e.get_device(&self.id))
            .map_err(|e| e.to_string())
    }
}

#[derive(Debug)]
pub enum FindError {
    NotFound { available: Vec<String> },
    Os(String),
}

/// COM MTA cho thread hiện tại. CHỈ gọi trên thread của riêng lõi (thread capture/player, thread
/// tạm liệt kê thiết bị, thread blocking của probe) — không bao giờ trên thread UI.
pub(crate) fn com_init() {
    let _ = wasapi::initialize_mta();
}

/// Liệt kê trên một thread TẠM chứ không trên thread gọi: thread UI của winit cần STA cho
/// OleInitialize, và một lần `initialize_mta` trước khi cửa sổ mở làm winit panic
/// (RPC_E_CHANGED_MODE). Liệt kê thiết bị chỉ mất vài mili-giây.
fn active(flow: Flow) -> Result<Vec<Device>, String> {
    std::thread::scope(|s| s.spawn(|| active_here(flow)).join()).unwrap_or_else(|_| Err("liệt kê thiết bị bị panic".into()))
}

fn active_here(flow: Flow) -> Result<Vec<Device>, String> {
    com_init();
    let enumerator = wasapi::DeviceEnumerator::new().map_err(|e| e.to_string())?;
    let collection = enumerator.get_device_collection(flow.direction()).map_err(|e| e.to_string())?;
    let mut out = Vec::new();
    for device in &collection {
        let device = device.map_err(|e| e.to_string())?;
        out.push(Device {
            name: device.get_friendlyname().map_err(|e| e.to_string())?,
            id: device.get_id().map_err(|e| e.to_string())?,
            flow,
        });
    }
    Ok(out)
}

/// Tên các thiết bị đang Active, để báo lỗi và dựng ô chọn thiết bị.
pub fn list_names(flow: Flow) -> Result<Vec<String>, String> {
    Ok(active(flow)?.into_iter().map(|d| d.name).collect())
}

/// Thiết bị ĐẦU TIÊN có tên chứa `pattern`. Không thấy thì KHÔNG tự chọn thiết bị khác.
pub fn find(flow: Flow, pattern: &str) -> Result<Device, FindError> {
    let devices = active(flow).map_err(FindError::Os)?;
    let names: Vec<String> = devices.iter().map(|d| d.name.clone()).collect();
    match device_match::find_index(&names, pattern) {
        Some(i) => Ok(devices.into_iter().nth(i).expect("chỉ số vừa tìm")),
        None => Err(FindError::NotFound { available: names }),
    }
}

/// Chữ y như `TranslationRun.NotFound` của bản C#.
pub fn not_found_message(key: &str, pattern: &str, available: &[String]) -> String {
    format!(
        "Không tìm thấy thiết bị nào khớp {key} = \"{pattern}\".\n\nMáy đang có:\n  {}\n\n\
         App KHÔNG tự chọn thiết bị khác: đổ bản dịch ra loa ngoài giữa cuộc họp \
         là hỏng theo cách tệ nhất.",
        available.join("\n  ")
    )
}

/// PCM f32 LE xen kênh → mono i16 LE, lấy TRUNG BÌNH các kênh (như bản C#).
///
/// Vì sao không xin thẳng WASAPI trả mono: `WaveFormat` 1 kênh của crate wasapi mang mask mặc định
/// FRONT_LEFT, nên mono "đúng" chỉ là kênh trái. Bắt đủ kênh của mix rồi tự lấy trung bình thì
/// không phụ thuộc mask.
pub(crate) fn downmix_f32_to_i16(pcm: &[u8], channels: usize) -> Vec<u8> {
    let channels = channels.max(1);
    pcm.chunks_exact(4 * channels)
        .flat_map(|frame| {
            let sum: f32 = frame.chunks_exact(4).map(|b| f32::from_le_bytes([b[0], b[1], b[2], b[3]])).sum();
            let v = (sum / channels as f32 * 32768.0).clamp(i16::MIN as f32, i16::MAX as f32);
            (v as i16).to_le_bytes()
        })
        .collect()
}

/// PCM i16 LE mono → xen `channels` kênh, mỗi kênh một bản sao (như adapter của bản C#).
///
/// Đo được: phát mono qua `WaveFormat` 1 kênh (mask mặc định FRONT_LEFT) thì tiếng CHỈ ra kênh
/// trái — bản dịch lọt một tai, và chiều nói chỉ vào kênh trái của cable.
pub(crate) fn upmix_mono_i16(pcm: &[u8], channels: usize) -> Vec<u8> {
    let channels = channels.max(1);
    pcm.chunks_exact(2).flat_map(|s| std::iter::repeat_n([s[0], s[1]], channels).flatten()).collect()
}

/// Lấy ĐÚNG `out.len()` byte từ đầu bộ đệm, hoặc không lấy gì (trả 0) nếu chưa đủ. Engine đọc
/// từng chunk 3200 byte (100 ms) như tài liệu API khuyến nghị: lấy lẻ thì mỗi vòng chỉ có
/// 10–15 ms, tức gấp 6–10 lần số tin nhắn WebSocket, và cổng im lặng xét trên cửa sổ 10 ms.
pub(crate) fn take_full(buf: &mut VecDeque<u8>, out: &mut [u8]) -> usize {
    if buf.len() < out.len() {
        return 0;
    }
    let n = out.len();
    for (dst, src) in out.iter_mut().zip(buf.drain(..n)) {
        *dst = src;
    }
    n
}

/// Đẩy vào bộ đệm có trần; tràn thì bỏ mẫu CŨ (thà mất tiếng cũ còn hơn trễ dồn). Bỏ theo bội
/// của 2 byte để không lệch biên mẫu i16.
pub(crate) fn push_capped(buf: &mut VecDeque<u8>, data: &[u8], cap: usize) {
    buf.extend(data);
    if buf.len() > cap {
        let excess = (buf.len() - cap + 1) & !1;
        buf.drain(..excess.min(buf.len()));
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn push_capped_bo_mau_cu_giu_bien_mau() {
        let mut b = VecDeque::new();
        push_capped(&mut b, &[1, 2, 3, 4], 4);
        push_capped(&mut b, &[5, 6], 4);
        assert_eq!(b.iter().copied().collect::<Vec<_>>(), vec![3, 4, 5, 6]);
    }

    fn f32le(samples: &[f32]) -> Vec<u8> {
        samples.iter().flat_map(|s| s.to_le_bytes()).collect()
    }

    fn i16le(samples: &[i16]) -> Vec<u8> {
        samples.iter().flat_map(|s| s.to_le_bytes()).collect()
    }

    #[test]
    fn downmix_hai_kenh_giong_nhau_giu_nguyen_muc() {
        // Mức 0,5 ở cả hai kênh phải ra 0,5 (16384) — không phải 0,25 như autoconvert sang i16.
        assert_eq!(downmix_f32_to_i16(&f32le(&[0.5, 0.5, -0.25, -0.25]), 2), i16le(&[16384, -8192]));
    }

    #[test]
    fn downmix_lay_trung_binh_cac_kenh() {
        assert_eq!(downmix_f32_to_i16(&f32le(&[0.0, 0.5]), 2), i16le(&[8192]));
    }

    #[test]
    fn downmix_kep_bien_khong_tran() {
        assert_eq!(downmix_f32_to_i16(&f32le(&[1.5, -2.0]), 1), i16le(&[i16::MAX, i16::MIN]));
    }

    #[test]
    fn upmix_nhan_ban_mau_ra_moi_kenh() {
        assert_eq!(upmix_mono_i16(&i16le(&[100, -200]), 2), i16le(&[100, 100, -200, -200]));
    }

    #[test]
    fn upmix_mot_kenh_giu_nguyen() {
        assert_eq!(upmix_mono_i16(&i16le(&[7, 8]), 1), i16le(&[7, 8]));
    }

    #[test]
    fn chua_du_mot_chunk_thi_khong_lay_gi() {
        let mut b: VecDeque<u8> = (0..3000u32).map(|i| i as u8).collect();
        let mut out = [0u8; 3200];
        assert_eq!(take_full(&mut b, &mut out), 0);
        assert_eq!(b.len(), 3000);
    }

    #[test]
    fn du_chunk_thi_lay_dung_mot_chunk_tu_dau() {
        let mut b: VecDeque<u8> = (0..3300u32).map(|i| (i % 251) as u8).collect();
        let mut out = [0u8; 3200];
        assert_eq!(take_full(&mut b, &mut out), 3200);
        assert_eq!(out[..3], [0, 1, 2]);
        assert_eq!(b.len(), 100);
    }

    #[test]
    fn not_found_liet_ke_thiet_bi() {
        let m = not_found_message("capture.deviceMatch", "X", &["A".into(), "B".into()]);
        assert!(m.contains("capture.deviceMatch = \"X\""));
        assert!(m.contains("\n  A\n  B"));
        assert!(m.contains("KHÔNG tự chọn"));
    }
}
