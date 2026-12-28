//! Có nên mở lại phiên sau khi một phiên kết thúc ngoài ý muốn hay không.

use std::time::Duration;

/// Cuộc họp một tiếng có thể rớt mạng vài lần rải rác, nên chỉ đếm hỏng LIÊN TIẾP.
pub const MAX_CONSECUTIVE_FAILURES: u32 = 5;

#[derive(Default)]
pub struct ReconnectPolicy {
    failures: u32,
}

impl ReconnectPolicy {
    pub fn new() -> Self {
        Self::default()
    }

    /// Hết quota (`1011 Resource has been exhausted`) không cứu được bằng thử lại: nối lại vòng
    /// lặp chỉ đốt nốt phần quota còn lại.
    pub fn is_fatal(close_reason: &str) -> bool {
        close_reason.contains("1011") || close_reason.to_lowercase().contains("exhausted")
    }

    /// Gọi khi server đã CHẤP NHẬN cấu hình (`setupComplete`), không phải khi vừa bắt tay xong:
    /// xoá sớm thì một lỗi giao thức dai dẳng (1007) làm app nối lại vô hạn mà không báo.
    pub fn reset(&mut self) {
        self.failures = 0;
    }

    pub fn should_retry(&mut self, close_reason: &str) -> bool {
        if Self::is_fatal(close_reason) {
            return false;
        }
        self.failures += 1;
        self.failures < MAX_CONSECUTIVE_FAILURES
    }

    pub fn consecutive_failures(&self) -> u32 {
        self.failures
    }
}

/// Chờ lâu dần giữa các lần thử lại: 1, 2, 4, 8 giây. Ngân sách thật ~15 giây vì `should_retry`
/// tăng bộ đếm trước khi so; nấc 16s để nâng MAX lên 6 là thành 31 giây.
pub fn backoff(consecutive_failures: u32) -> Duration {
    Duration::from_secs(1 << consecutive_failures.saturating_sub(1).min(4))
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::Duration;

    #[test]
    fn het_quota_thi_dung_han_khong_noi_lai() {
        let mut policy = ReconnectPolicy::new();
        assert!(!policy.should_retry("1011 InternalServerError — Resource has been exhausted"));
    }

    #[test]
    fn nhan_ra_het_quota_qua_ma_1011() {
        assert!(ReconnectPolicy::is_fatal("1011 InternalServerError — bat ky"));
    }

    #[test]
    fn nhan_ra_het_quota_qua_chu_exhausted_du_ma_khac() {
        assert!(ReconnectPolicy::is_fatal("1008 PolicyViolation — quota EXHAUSTED"));
    }

    #[test]
    fn loi_thoang_qua_thi_van_thu_lai() {
        assert!(ReconnectPolicy::new().should_retry("mat mang"));
    }

    #[test]
    fn hong_lien_tiep_qua_han_thi_bo_cuoc() {
        let mut policy = ReconnectPolicy::new();
        for _ in 1..MAX_CONSECUTIVE_FAILURES {
            assert!(policy.should_retry("mat mang"));
        }
        assert!(!policy.should_retry("mat mang"));
    }

    #[test]
    fn mo_duoc_mot_phien_thi_xoa_bo_dem_hong() {
        let mut policy = ReconnectPolicy::new();
        for _ in 1..MAX_CONSECUTIVE_FAILURES {
            policy.should_retry("mat mang");
        }
        policy.reset();
        assert_eq!(policy.consecutive_failures(), 0);
        assert!(policy.should_retry("mat mang"));
    }

    #[test]
    fn ly_do_rong_khong_lam_sap_chinh_sach() {
        assert!(ReconnectPolicy::new().should_retry(""));
        assert!(!ReconnectPolicy::is_fatal(""));
    }

    #[test]
    fn backoff_1_2_4_8_16() {
        let s = Duration::from_secs;
        assert_eq!(backoff(0), s(1));
        assert_eq!(backoff(1), s(1));
        assert_eq!(backoff(2), s(2));
        assert_eq!(backoff(3), s(4));
        assert_eq!(backoff(4), s(8));
        assert_eq!(backoff(5), s(16));
        assert_eq!(backoff(9), s(16));
    }
}
