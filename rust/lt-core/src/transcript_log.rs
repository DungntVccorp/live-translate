//! Ghi transcript gốc và transcript dịch ra file, một file mỗi lần bật.
//!
//! API trả hai transcript này miễn phí cùng audio. Chúng là phương tiện chẩn đoán duy nhất tách
//! bạch được "không nghe thấy gì" với "không dịch được" — bỏ chúng đi là mù.

use std::fs::{File, OpenOptions};
use std::io::{self, Write};
use std::path::{Path, PathBuf};
use std::sync::Mutex;

pub use chrono::NaiveDateTime;

/// `suffix`: tên chiều ("nghe"/"noi"). Hai chiều bật cùng giây không được đè file nhau.
pub fn file_name_for(at: NaiveDateTime, suffix: Option<&str>) -> String {
    let suffix = suffix.filter(|s| !s.is_empty()).map(|s| format!("_{s}")).unwrap_or_default();
    format!("{}{suffix}.log", at.format("%Y-%m-%d_%H%M%S"))
}

pub struct TranscriptLog {
    path: PathBuf,
    file: Mutex<File>,
}

impl TranscriptLog {
    pub fn create(dir: &Path, now: NaiveDateTime, suffix: Option<&str>) -> io::Result<Self> {
        std::fs::create_dir_all(dir)?;
        let path = dir.join(file_name_for(now, suffix));
        let mut file = OpenOptions::new().create(true).append(true).open(&path)?;
        // UTF-8 có BOM: Notepad cũ và vài trình xem log trên Windows đoán sai codepage nếu thiếu.
        if file.metadata()?.len() == 0 {
            file.write_all(&[0xEF, 0xBB, 0xBF])?;
        }
        Ok(Self { path, file: Mutex::new(file) })
    }

    pub fn path(&self) -> &Path {
        &self.path
    }

    /// Gọi được từ nhiều thread. Mỗi dòng ghi thẳng xuống đĩa (File không đệm): app có thể bị tắt
    /// đột ngột, log mất là mất chẩn đoán. Lỗi ghi bị bỏ qua — log không được giết buổi họp.
    pub fn line(&self, text: &str) {
        if let Ok(mut f) = self.file.lock() {
            let _ = writeln!(f, "{text}");
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use chrono::NaiveDate;
    use std::path::PathBuf;

    fn at(y: i32, mo: u32, d: u32, h: u32, mi: u32, s: u32) -> NaiveDateTime {
        NaiveDate::from_ymd_opt(y, mo, d).unwrap().and_hms_opt(h, mi, s).unwrap()
    }

    /// Thư mục tạm riêng cho mỗi test, tự xoá khi drop.
    struct TempDir(PathBuf);
    impl TempDir {
        fn new(name: &str) -> Self {
            let p = std::env::temp_dir().join(format!("lt-test-{}-{name}", std::process::id()));
            let _ = std::fs::remove_dir_all(&p);
            Self(p)
        }
    }
    impl Drop for TempDir {
        fn drop(&mut self) {
            let _ = std::fs::remove_dir_all(&self.0);
        }
    }

    #[test]
    fn ten_file_theo_thoi_diem_mo_phien() {
        assert_eq!(file_name_for(at(2026, 9, 11, 15, 34, 52), None), "2026-09-11_153452.log");
    }

    #[test]
    fn ten_file_dem_du_chu_so() {
        assert_eq!(file_name_for(at(2026, 1, 2, 3, 4, 5), None), "2026-01-02_030405.log");
    }

    #[test]
    fn ghi_duoc_va_doc_lai_duoc() {
        let dir = TempDir::new("ghi");
        let path = {
            let log = TranscriptLog::create(&dir.0, at(2026, 9, 11, 1, 2, 3), None).unwrap();
            log.line("dòng có dấu tiếng Việt");
            log.path().to_owned()
        };
        assert!(std::fs::read_to_string(path).unwrap().contains("dòng có dấu tiếng Việt"));
    }

    #[test]
    fn ten_file_co_hau_to_chieu() {
        assert_eq!(file_name_for(at(2026, 10, 12, 9, 30, 0), Some("nghe")), "2026-10-12_093000_nghe.log");
    }

    #[test]
    fn hai_chieu_bat_cung_giay_ra_hai_file_khac_nhau() {
        let dir = TempDir::new("haichieu");
        let now = at(2026, 10, 12, 9, 30, 0);
        let nghe = TranscriptLog::create(&dir.0, now, Some("nghe")).unwrap();
        let noi = TranscriptLog::create(&dir.0, now, Some("noi")).unwrap();
        assert_ne!(nghe.path(), noi.path());
        assert!(noi.path().to_string_lossy().ends_with("_noi.log"));
    }

    #[test]
    fn ghi_duoc_vao_thu_muc_co_dau_cach_va_unicode() {
        let dir = TempDir::new("unicode");
        let target = dir.0.join("Công cụ thử").join("Live Translate");
        let path = {
            let log = TranscriptLog::create(&target, at(2026, 12, 15, 8, 0, 0), Some("nghe")).unwrap();
            log.line("GỐC [vi] xin chào");
            log.path().to_owned()
        };
        let bytes = std::fs::read(&path).unwrap();
        assert!(bytes.starts_with(&[0xEF, 0xBB, 0xBF]), "thiếu BOM");
        assert!(String::from_utf8_lossy(&bytes).contains("GỐC [vi] xin chào"));
    }

    #[test]
    fn ghi_tu_nhieu_thread_khong_mat_dong() {
        let dir = TempDir::new("threads");
        let log = std::sync::Arc::new(TranscriptLog::create(&dir.0, at(2026, 1, 1, 0, 0, 0), None).unwrap());
        let handles: Vec<_> = (0..4)
            .map(|t| {
                let log = log.clone();
                std::thread::spawn(move || (0..50).for_each(|i| log.line(&format!("t{t} dòng {i}"))))
            })
            .collect();
        handles.into_iter().for_each(|h| h.join().unwrap());
        let text = std::fs::read_to_string(log.path()).unwrap();
        assert_eq!(text.lines().count(), 200);
    }
}
