//! Ngân sách gửi theo đồng hồ thực: không bao giờ được sản xuất nhanh hơn real-time.
//!
//! Spike C# đã gửi 213 kB/s thay vì 32 kB/s và chết quota (1011) ở giây 19. Ngân sách theo thời
//! gian trôi cũng là thứ cho phép đẩy bù sau khi xoay phiên: trong lúc hở, đồng hồ vẫn chạy nên
//! phần tồn đọng được gửi nốt thay vì mất.

use std::time::Duration;

/// 16000 Hz × 2 byte mỗi mẫu. API bắt buộc định dạng này.
pub const BYTES_PER_SECOND: i64 = 32_000;

/// Trần tín dụng tích luỹ: đủ nuốt khoảng hở 0,83s lúc xoay phiên, không đủ thành một cú dồn
/// (cú dồn sau khoảng hở dài là cách đã ăn 1011 ở spike).
const MAX_CREDIT: i64 = 2 * BYTES_PER_SECOND;

#[derive(Default)]
pub struct WirePacer {
    produced: i64,
}

impl WirePacer {
    pub fn new() -> Self {
        Self::default()
    }

    /// Đã được phép sản xuất thêm chưa. Tác dụng phụ: kẹp trần tín dụng tích luỹ.
    pub fn may_produce(&mut self, elapsed: Duration) -> bool {
        let due = (elapsed.as_secs_f64() * BYTES_PER_SECOND as f64) as i64;
        self.produced = self.produced.max(due - MAX_CREDIT);
        self.produced < due
    }

    pub fn produced(&mut self, bytes: usize) {
        self.produced += bytes as i64;
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::Duration;

    const CHUNK: usize = 3200; // 100ms @ 16kHz mono 16-bit

    fn ms(v: u64) -> Duration {
        Duration::from_millis(v)
    }

    #[test]
    fn luc_bat_dau_chua_duoc_san_xuat_gi() {
        let mut pacer = WirePacer::new();
        assert!(!pacer.may_produce(Duration::ZERO));
    }

    #[test]
    fn sau_100ms_duoc_san_xuat_dung_mot_chunk() {
        let mut pacer = WirePacer::new();
        assert!(pacer.may_produce(ms(100)));
        pacer.produced(CHUNK);
        assert!(!pacer.may_produce(ms(100)));
    }

    #[test]
    fn thoi_gian_troi_tiep_thi_lai_duoc_san_xuat() {
        let mut pacer = WirePacer::new();
        pacer.produced(CHUNK);
        assert!(!pacer.may_produce(ms(100)));
        assert!(pacer.may_produce(ms(200)));
    }

    #[test]
    fn khong_cho_chay_nhanh_hon_real_time_du_goi_lien_tuc() {
        // Đây chính là kịch bản đã đốt quota: vòng lặp gọi liên tục, không ai chặn.
        let mut pacer = WirePacer::new();
        let now = ms(1000);
        let mut sent = 0;
        while pacer.may_produce(now) && sent < 1000 {
            pacer.produced(CHUNK);
            sent += 1;
        }
        // 1 giây audio = 32000 byte = đúng 10 chunk.
        assert_eq!(sent, 10);
    }

    #[test]
    fn san_xuat_het_ngan_sach_roi_thi_phai_cho_dong_ho_duoi_kip() {
        let mut pacer = WirePacer::new();
        pacer.produced(BYTES_PER_SECOND as usize);
        assert!(!pacer.may_produce(ms(1000)));
        // Đếm theo byte chứ không theo chunk: nhích 50ms là mở lại.
        assert!(pacer.may_produce(ms(1050)));
    }

    #[test]
    fn san_xuat_vuot_ngan_sach_khong_lam_hong_phep_tinh() {
        let mut pacer = WirePacer::new();
        pacer.produced(BYTES_PER_SECOND as usize * 5);
        assert!(!pacer.may_produce(ms(1000)));
        assert!(!pacer.may_produce(ms(5000)));
        assert!(pacer.may_produce(ms(6000)));
    }

    #[test]
    fn ho_dai_thi_chi_duoc_bu_toi_da_hai_giay() {
        let mut pacer = WirePacer::new();
        let moc_muoi_giay = ms(10_000);
        let mut da_day = 0;
        while pacer.may_produce(moc_muoi_giay) {
            pacer.produced(CHUNK);
            da_day += CHUNK;
        }
        // Hai giây, không phải mười.
        assert_eq!(da_day as i64, 2 * BYTES_PER_SECOND);
    }

    #[test]
    fn ngan_sach_dung_32000_byte_moi_giay() {
        assert_eq!(BYTES_PER_SECOND, 32_000);
    }
}
