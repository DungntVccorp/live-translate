//! Quyết định một chunk PCM 16-bit mono có đáng gửi lên API hay không.
//!
//! Đây không phải tối ưu, đây là lõi. Đo được trên máy đích: VB-CABLE giữ stream sống vĩnh viễn
//! và bơm silence ở full rate kể cả khi không có gì phát. Không có lớp này thì client stream im
//! lặng lên Gemini suốt cuộc họp. Đo thực tế: chặn được 86,8% lưu lượng ở mật độ nói ~11%.

use std::time::Duration;

pub struct EnergyGate {
    threshold: f32,
    hangover: Duration,
    /// Option chứ không phải giá trị cực tiểu: trừ với cực tiểu là tràn (bẫy của spike C#).
    last_voice: Option<Duration>,
}

impl EnergyGate {
    pub fn new(threshold: f32, hangover: Duration) -> Self {
        Self { threshold, hangover, last_voice: None }
    }

    /// Biên độ đỉnh của chunk PCM i16 LE, theo tỉ lệ 0..1 của toàn thang.
    pub fn peak(pcm16: &[u8]) -> f32 {
        pcm16
            .chunks_exact(2)
            .map(|b| (i16::from_le_bytes([b[0], b[1]]) as f32 / 32768.0).abs())
            .fold(0.0, f32::max)
    }

    /// Phải LỚN HƠN ngưỡng mới tính là có tiếng — nếu chỉ cần bằng thì ngưỡng 0 cho cả im lặng
    /// tuyệt đối đi qua.
    pub fn should_send(&mut self, pcm16: &[u8], now: Duration) -> bool {
        if Self::peak(pcm16) > self.threshold {
            self.last_voice = Some(now);
        }
        self.last_voice
            .is_some_and(|last| now.saturating_sub(last) <= self.hangover)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::Duration;

    const THRESHOLD: f32 = 0.005;
    const HANGOVER: Duration = Duration::from_millis(600);

    /// Chunk toàn số 0 — đúng thứ VB-CABLE bơm ra khi rảnh.
    fn silence() -> Vec<u8> {
        vec![0; 1600 * 2]
    }

    /// Chunk có biên độ đặt trước, tính theo tỉ lệ của toàn thang.
    fn tone(amplitude: f32) -> Vec<u8> {
        let value = (amplitude * i16::MAX as f32) as i16;
        std::iter::repeat(value.to_le_bytes()).take(1600).flatten().collect()
    }

    fn secs(s: f64) -> Duration {
        Duration::from_secs_f64(s)
    }

    #[test]
    fn peak_cua_im_lang_tuyet_doi_la_khong() {
        assert_eq!(EnergyGate::peak(&silence()), 0.0);
    }

    #[test]
    fn peak_doc_dung_bien_do() {
        // Sai số cho phép vì i16::MAX là 32767 còn chia thì dùng 32768.
        let p = EnergyGate::peak(&tone(0.5));
        assert!((0.49..=0.51).contains(&p), "{p}");
    }

    #[test]
    fn im_lang_thi_khong_gui() {
        let mut gate = EnergyGate::new(THRESHOLD, HANGOVER);
        assert!(!gate.should_send(&silence(), Duration::ZERO));
    }

    #[test]
    fn co_tieng_thi_gui() {
        let mut gate = EnergyGate::new(THRESHOLD, HANGOVER);
        assert!(gate.should_send(&tone(0.9), Duration::ZERO));
    }

    #[test]
    fn bien_do_dung_bang_nguong_thi_khong_tinh_la_tieng() {
        // Phải LỚN HƠN ngưỡng. Nếu không thì một ngưỡng 0 sẽ cho cả im lặng đi qua.
        let mut gate = EnergyGate::new(EnergyGate::peak(&tone(0.5)), HANGOVER);
        assert!(!gate.should_send(&tone(0.5), Duration::ZERO));
    }

    #[test]
    fn nguong_bang_khong_van_chan_duoc_im_lang_tuyet_doi() {
        let mut gate = EnergyGate::new(0.0, HANGOVER);
        assert!(!gate.should_send(&silence(), Duration::ZERO));
    }

    #[test]
    fn trong_hangover_thi_im_lang_van_duoc_gui() {
        let mut gate = EnergyGate::new(THRESHOLD, HANGOVER);
        gate.should_send(&tone(0.9), secs(1.0));
        // Đuôi từ cuối câu nằm ở đây. Cắt là mất chữ.
        assert!(gate.should_send(&silence(), secs(1.5)));
    }

    #[test]
    fn dung_bien_hangover_van_con_duoc_gui() {
        let mut gate = EnergyGate::new(THRESHOLD, HANGOVER);
        gate.should_send(&tone(0.9), secs(1.0));
        assert!(gate.should_send(&silence(), secs(1.6)));
    }

    #[test]
    fn qua_hangover_thi_ngung_gui() {
        let mut gate = EnergyGate::new(THRESHOLD, HANGOVER);
        gate.should_send(&tone(0.9), secs(1.0));
        assert!(!gate.should_send(&silence(), secs(1.7)));
    }

    #[test]
    fn tieng_moi_lam_moi_lai_hangover() {
        let mut gate = EnergyGate::new(THRESHOLD, HANGOVER);
        gate.should_send(&tone(0.9), secs(1.0));
        gate.should_send(&tone(0.9), secs(1.5));
        assert!(gate.should_send(&silence(), secs(2.0)));
    }

    #[test]
    fn chua_tung_co_tieng_thi_khong_gui_du_thoi_gian_troi_bao_lau() {
        // Bẫy đã mắc trong spike C#: mốc "lần cuối có tiếng" khởi tạo bằng giá trị cực tiểu rồi
        // đem trừ sẽ tràn.
        let mut gate = EnergyGate::new(THRESHOLD, HANGOVER);
        assert!(!gate.should_send(&silence(), Duration::from_secs(10 * 3600)));
    }
}
