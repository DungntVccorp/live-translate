//! Quyết định khi nào xoay sang phiên WebSocket mới.
//!
//! Đo được: server gửi `goAway` ở ~540,6s mỗi phiên rồi abort 50s sau, và cả hai phiên đều chết
//! bằng `1008 — client failed to close the connection after receiving a GoAway signal`: đóng sau
//! goAway là NGHĨA VỤ của client. Nên ta xoay chủ động ở 510s. `go_away_received` chỉ là lưới an
//! toàn phòng khi Google đổi mốc.

use std::time::Duration;

pub struct SessionClock {
    rotate_after: Duration,
    opened_at: Duration,
    go_away_seen: bool,
}

impl SessionClock {
    pub fn new(rotate_after: Duration) -> Self {
        Self { rotate_after, opened_at: Duration::ZERO, go_away_seen: false }
    }

    pub fn session_opened(&mut self, now: Duration) {
        self.opened_at = now;
        // Xoá cờ của phiên cũ, không thì phiên mới xoay ngay và app quay vòng.
        self.go_away_seen = false;
    }

    pub fn go_away_received(&mut self) {
        self.go_away_seen = true;
    }

    pub fn should_rotate(&self, now: Duration) -> bool {
        self.go_away_seen || now.saturating_sub(self.opened_at) >= self.rotate_after
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::Duration;

    fn s(v: u64) -> Duration {
        Duration::from_secs(v)
    }

    fn opened(at: Duration) -> SessionClock {
        let mut clock = SessionClock::new(s(510));
        clock.session_opened(at);
        clock
    }

    #[test]
    fn chua_toi_han_thi_khong_xoay() {
        assert!(!opened(s(0)).should_rotate(s(509)));
    }

    #[test]
    fn dung_han_thi_xoay() {
        assert!(opened(s(0)).should_rotate(s(510)));
    }

    #[test]
    fn han_tinh_tu_luc_phien_mo_chu_khong_phai_tu_luc_app_chay() {
        let clock = opened(s(600));
        assert!(!clock.should_rotate(s(1109)));
        assert!(clock.should_rotate(s(1110)));
    }

    #[test]
    fn go_away_kich_xoay_ngay_lap_tuc() {
        let mut clock = opened(s(0));
        clock.go_away_received();
        assert!(clock.should_rotate(s(1)));
    }

    #[test]
    fn mo_phien_moi_thi_xoa_co_go_away_cua_phien_cu() {
        let mut clock = opened(s(0));
        clock.go_away_received();
        clock.session_opened(s(600));
        assert!(!clock.should_rotate(s(601)));
    }

    #[test]
    fn mot_phien_khong_xoay_hai_lan_vi_co_cu_sot_lai() {
        let mut clock = opened(s(0));
        assert!(clock.should_rotate(s(510)));
        clock.session_opened(s(511));
        assert!(!clock.should_rotate(s(900)));
    }
}
