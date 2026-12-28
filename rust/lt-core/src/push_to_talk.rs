//! Quyết định chunk nào của chiều nói được gửi, theo trạng thái phím push-to-talk.
//!
//! Có **đuôi** vì mic trễ vài chục mili-giây và người ta hay nhả phím trước khi dứt âm cuối. Có
//! pha `Flush` vì dừng gửi đột ngột thì server giữ câu cuối lại và trả nó ra ở ĐẦU lượt sau;
//! `audioStreamEnd` không có tác dụng trên model live-translate, im lặng thật thì có (spike
//! 2026-10-12). Không giữ đồng hồ riêng: thời điểm do người gọi đưa vào.

use std::time::Duration;

#[derive(Debug, PartialEq, Eq, Clone, Copy)]
pub enum TalkDecision {
    /// Bỏ chunk này: không ai đang nói.
    Drop,
    /// Gửi chunk này (vẫn còn qua cổng im lặng phía sau).
    Send,
    /// Gửi chunk TOÀN SỐ 0 thay cho chunk này, bỏ qua cổng im lặng.
    Flush,
    /// Bỏ chunk này: lượt nói vừa hết. Đúng một lần sau mỗi lượt.
    EndTurn,
}

pub struct PushToTalkGate {
    tail: Duration,
    flush: Duration,
    in_turn: bool,
    released_at: Option<Duration>,
}

impl PushToTalkGate {
    /// `flush` = 0: báo hết lượt ngay khi hết đuôi.
    pub fn new(tail: Duration, flush: Duration) -> Self {
        Self { tail, flush, in_turn: false, released_at: None }
    }

    pub fn next(&mut self, held: bool, now: Duration) -> TalkDecision {
        if held {
            // Giữ lại giữa đuôi là CÙNG một lượt.
            self.in_turn = true;
            self.released_at = None;
            return TalkDecision::Send;
        }
        if !self.in_turn {
            return TalkDecision::Drop;
        }
        let since = now.saturating_sub(*self.released_at.get_or_insert(now));
        if since < self.tail {
            return TalkDecision::Send;
        }
        if since < self.tail + self.flush {
            return TalkDecision::Flush;
        }
        self.in_turn = false;
        self.released_at = None;
        TalkDecision::EndTurn
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::Duration;
    use TalkDecision::*;

    fn ms(v: u64) -> Duration {
        Duration::from_millis(v)
    }

    fn gate(tail: u64) -> PushToTalkGate {
        PushToTalkGate::new(ms(tail), Duration::ZERO)
    }

    fn gate_flush(tail: u64, flush: u64) -> PushToTalkGate {
        PushToTalkGate::new(ms(tail), ms(flush))
    }

    #[test]
    fn chua_tung_giu_phim_thi_bo_het() {
        let mut g = gate(300);
        assert_eq!(g.next(false, ms(0)), Drop);
        assert_eq!(g.next(false, ms(5000)), Drop);
    }

    #[test]
    fn dang_giu_phim_thi_gui() {
        let mut g = gate(300);
        assert_eq!(g.next(true, ms(0)), Send);
        assert_eq!(g.next(true, ms(100)), Send);
    }

    #[test]
    fn nha_phim_thi_gui_not_duoi_roi_bao_het_luot_dung_mot_lan() {
        let mut g = gate(300);
        assert_eq!(g.next(true, ms(0)), Send);
        assert_eq!(g.next(false, ms(100)), Send); // mốc nhả
        assert_eq!(g.next(false, ms(399)), Send); // còn trong đuôi
        assert_eq!(g.next(false, ms(400)), EndTurn); // đủ 300 ms
        assert_eq!(g.next(false, ms(500)), Drop);
        assert_eq!(g.next(false, ms(600)), Drop);
    }

    #[test]
    fn giu_lai_giua_duoi_thi_tiep_tuc_luot_cu_khong_bao_het_luot() {
        let mut g = gate(300);
        assert_eq!(g.next(true, ms(0)), Send);
        assert_eq!(g.next(false, ms(100)), Send);
        assert_eq!(g.next(true, ms(200)), Send); // giữ lại: đuôi xoá
        assert_eq!(g.next(false, ms(300)), Send); // mốc nhả MỚI
        assert_eq!(g.next(false, ms(500)), Send); // 200 ms < 300
        assert_eq!(g.next(false, ms(600)), EndTurn);
    }

    #[test]
    fn duoi_bang_khong_thi_bao_het_luot_ngay_khi_nha() {
        let mut g = gate(0);
        assert_eq!(g.next(true, ms(0)), Send);
        assert_eq!(g.next(false, ms(100)), EndTurn);
        assert_eq!(g.next(false, ms(200)), Drop);
    }

    #[test]
    fn luot_thu_hai_cung_bao_het_luot() {
        let mut g = gate(300);
        g.next(true, ms(0));
        g.next(false, ms(100));
        assert_eq!(g.next(false, ms(400)), EndTurn);
        assert_eq!(g.next(true, ms(1000)), Send);
        assert_eq!(g.next(false, ms(1100)), Send);
        assert_eq!(g.next(false, ms(1400)), EndTurn);
        assert_eq!(g.next(false, ms(1500)), Drop);
    }

    #[test]
    fn het_duoi_thi_flush_du_thoi_gian_roi_moi_het_luot() {
        let mut g = gate_flush(300, 1000);
        assert_eq!(g.next(true, ms(0)), Send);
        assert_eq!(g.next(false, ms(100)), Send);
        assert_eq!(g.next(false, ms(399)), Send);
        assert_eq!(g.next(false, ms(400)), Flush);
        assert_eq!(g.next(false, ms(1399)), Flush);
        assert_eq!(g.next(false, ms(1400)), EndTurn);
        assert_eq!(g.next(false, ms(1500)), Drop);
    }

    #[test]
    fn giu_lai_giua_flush_thi_tiep_tuc_luot_cu_va_luot_sau_van_flush() {
        let mut g = gate_flush(300, 1000);
        g.next(true, ms(0));
        g.next(false, ms(100));
        assert_eq!(g.next(false, ms(500)), Flush);
        assert_eq!(g.next(true, ms(600)), Send); // giữ lại: cùng lượt
        assert_eq!(g.next(false, ms(700)), Send); // mốc nhả MỚI
        assert_eq!(g.next(false, ms(1000)), Flush);
        assert_eq!(g.next(false, ms(2000)), EndTurn);
        assert_eq!(g.next(false, ms(2100)), Drop);
    }

    #[test]
    fn duoi_bang_khong_thi_flush_ngay_khi_nha() {
        let mut g = gate_flush(0, 200);
        assert_eq!(g.next(true, ms(0)), Send);
        assert_eq!(g.next(false, ms(100)), Flush);
        assert_eq!(g.next(false, ms(299)), Flush);
        assert_eq!(g.next(false, ms(300)), EndTurn);
    }
}
