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

    #[test]
    fn not_found_liet_ke_thiet_bi() {
        let m = not_found_message("capture.deviceMatch", "X", &["A".into(), "B".into()]);
        assert!(m.contains("capture.deviceMatch = \"X\""));
        assert!(m.contains("\n  A\n  B"));
        assert!(m.contains("KHÔNG tự chọn"));
    }
}
