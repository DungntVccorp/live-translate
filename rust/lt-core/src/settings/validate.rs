//! Trả về thông điệp lỗi tiếng Việt, hoặc `None` nếu hợp lệ. Thông điệp KHÔNG BAO GIỜ chứa apiKey.
//! Port nguyên `SettingsValidator.cs`: cùng thứ tự kiểm, cùng chữ.

use super::{AppSettings, SpeakSettings};

/// Server gửi goAway ở giây 540,6 của mỗi phiên. Xoay muộn hơn là để server abort.
pub const MAX_ROTATE_AFTER_SECONDS: i32 = 540;

/// Ghi trong mọi thông điệp về phím: đây là cái bẫy người dùng không tự đoán ra.
pub const KEY_NOT_SWALLOWED: &str =
    "Phím KHÔNG bị nuốt: nó vẫn tới app đang focus, nên chọn phím app họp không dùng.";

fn blank(s: &str) -> bool {
    s.trim().is_empty()
}

pub fn validate(s: &AppSettings) -> Option<String> {
    let err = |m: &str| Some(m.to_owned());

    if blank(&s.model) {
        return err("model không được để trống.");
    }
    if blank(&s.target_language_code) {
        return err("targetLanguageCode không được để trống.");
    }
    if blank(&s.capture_device_match) {
        return err("capture.deviceMatch không được để trống.");
    }
    if blank(&s.output_device_match) {
        return err("output.deviceMatch không được để trống.");
    }
    if may_resolve_to_same_device(&s.capture_device_match, &s.output_device_match) {
        return err("capture.deviceMatch và output.deviceMatch có thể trỏ cùng một thiết bị. \
                    Bản dịch sẽ bị bắt lại rồi dịch tiếp, thành vòng lặp vô hạn.");
    }
    if !(0.0..=1.0).contains(&s.gate_threshold) {
        return err("gate.threshold phải nằm trong khoảng 0..1.");
    }
    if s.gate_hangover_ms < 0 {
        return err("gate.hangoverMs không được âm.");
    }
    if s.rotate_after_seconds <= 0 {
        return err("session.rotateAfterSeconds phải lớn hơn 0.");
    }
    if s.rotate_after_seconds >= MAX_ROTATE_AFTER_SECONDS {
        return Some(format!(
            "session.rotateAfterSeconds phải nhỏ hơn {MAX_ROTATE_AFTER_SECONDS}. \
             Server gửi goAway ở giây 540,6 của mỗi phiên; xoay muộn hơn thế là để \
             server abort thay vì mình chủ động đóng."
        ));
    }
    s.speak.as_ref().and_then(|sp| validate_speak(sp, &s.capture_device_match))
}

/// Kiểm thêm những gì chỉ cần khi thực sự bắt đầu dịch.
pub fn validate_before_start(s: &AppSettings) -> Option<String> {
    validate(s).or_else(|| {
        blank(&s.api_key).then(|| {
            "Chưa có apiKey trong settings.json. \
             Lấy key tại https://aistudio.google.com/apikey rồi điền vào ⚙ Cài đặt."
                .to_owned()
        })
    })
}

fn validate_speak(sp: &SpeakSettings, listen_capture: &str) -> Option<String> {
    let err = |m: &str| Some(m.to_owned());

    if blank(&sp.target_language_code) {
        return err("speak.targetLanguageCode không được để trống.");
    }
    if blank(&sp.capture_device_match) {
        return err("speak.capture.deviceMatch bắt buộc khi có mục speak — tên mic khác nhau trên mỗi \
                    máy, đoán sai là dịch nhầm thiết bị. Chọn mic ở thẻ Nói hoặc ghi vào settings.json.");
    }
    if blank(&sp.output_device_match) {
        return err("speak.output.deviceMatch không được để trống.");
    }
    if !(0.0..=1.0).contains(&sp.gate_threshold) {
        return err("speak.gate.threshold phải nằm trong khoảng 0..1.");
    }
    if sp.gate_hangover_ms < 0 {
        return err("speak.gate.hangoverMs không được âm.");
    }
    if sp.push_to_talk_tail_ms < 0 {
        return err("speak.pushToTalk.tailMs không được âm.");
    }
    // Chống vòng lặp chéo: tiếng Nhật bơm vào speak.output mà chiều nghe lại bắt chính thiết bị
    // đó thì nó bị dịch ngược về tai người dùng.
    if may_resolve_to_same_device(&sp.output_device_match, listen_capture) {
        return err("speak.output.deviceMatch và capture.deviceMatch (chiều nghe) có thể trỏ cùng một \
                    thiết bị. Tiếng Nhật bơm vào app họp sẽ bị chiều nghe bắt lại rồi dịch về tai bạn.");
    }
    None
}

/// deviceMatch khớp theo chuỗi con, nên "CABLE" và "CABLE Input" là hai chuỗi khác nhau mà trỏ
/// cùng một thiết bị. So bằng nhau thôi là để lọt đúng cái bẫy đó.
fn may_resolve_to_same_device(a: &str, b: &str) -> bool {
    let (a, b) = (a.to_lowercase(), b.to_lowercase());
    a.contains(&b) || b.contains(&a)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::settings::{keys, AppSettings, SpeakSettings};

    fn valid() -> AppSettings {
        AppSettings { api_key: "key-bat-ky".into(), ..AppSettings::default() }
    }

    fn with_speak(sp: SpeakSettings) -> AppSettings {
        AppSettings { speak: Some(sp), ..AppSettings::default() }
    }

    fn devices(capture: &str, output: &str) -> AppSettings {
        AppSettings { capture_device_match: capture.into(), output_device_match: output.into(), ..valid() }
    }

    #[test]
    fn cau_hinh_mac_dinh_kem_key_la_hop_le() {
        assert_eq!(validate(&valid()), None);
        assert_eq!(validate_before_start(&valid()), None);
    }

    #[test]
    fn mac_dinh_khong_co_key_van_hop_le_o_muc_cau_hinh() {
        assert_eq!(validate(&AppSettings::default()), None);
    }

    #[test]
    fn thieu_key_thi_chan_luc_bat_dau() {
        let e = validate_before_start(&AppSettings::default()).unwrap();
        assert!(e.contains("apiKey"), "{e}");
    }

    #[test]
    fn thieu_key_bao_dien_vao_cai_dat() {
        let e = validate_before_start(&AppSettings::default()).unwrap();
        assert!(e.contains("rồi điền vào ⚙ Cài đặt"), "{e}");
        assert!(!e.contains("tải lại cấu hình"), "{e}");
    }

    #[test]
    fn model_rong_bi_tu_choi() {
        let e = validate(&AppSettings { model: "  ".into(), ..valid() }).unwrap();
        assert!(e.contains("model"), "{e}");
    }

    #[test]
    fn hai_device_match_giong_het_nhau_bi_tu_choi() {
        let e = validate(&devices("CABLE Input", "CABLE Input")).unwrap();
        assert!(e.contains("vòng lặp"), "{e}");
    }

    #[test]
    fn mot_device_match_la_chuoi_con_cua_cai_kia_cung_bi_tu_choi() {
        assert!(validate(&devices("CABLE", "CABLE Input")).is_some());
        assert!(validate(&devices("CABLE Input", "CABLE")).is_some());
    }

    #[test]
    fn so_sanh_device_match_khong_phan_biet_hoa_thuong() {
        assert!(validate(&devices("cable input", "CABLE Input")).is_some());
    }

    #[test]
    fn device_match_de_trong_bi_tu_choi() {
        assert!(validate(&AppSettings { capture_device_match: "  ".into(), ..valid() }).is_some());
        assert!(validate(&AppSettings { output_device_match: "".into(), ..valid() }).is_some());
    }

    #[test]
    fn target_language_code_de_trong_bi_tu_choi() {
        assert!(validate(&AppSettings { target_language_code: "".into(), ..valid() }).is_some());
    }

    #[test]
    fn nguong_ngoai_khoang_0_1_bi_tu_choi() {
        let t = |v: f32| validate(&AppSettings { gate_threshold: v, ..valid() });
        assert!(t(-0.1).is_some());
        assert!(t(1.5).is_some());
        assert!(t(0.0).is_none());
        assert!(t(1.0).is_none());
    }

    #[test]
    fn hangover_am_bi_tu_choi() {
        assert!(validate(&AppSettings { gate_hangover_ms: -1, ..valid() }).is_some());
    }

    #[test]
    fn xoay_phien_muon_hon_moc_go_away_bi_tu_choi() {
        let e = validate(&AppSettings { rotate_after_seconds: 540, ..valid() }).unwrap();
        assert!(e.contains("540"), "{e}");
    }

    #[test]
    fn xoay_phien_539_van_duoc_chap_nhan() {
        assert_eq!(validate(&AppSettings { rotate_after_seconds: 539, ..valid() }), None);
    }

    #[test]
    fn xoay_phien_khong_duong_bi_tu_choi() {
        assert!(validate(&AppSettings { rotate_after_seconds: 0, ..valid() }).is_some());
        assert!(validate(&AppSettings { rotate_after_seconds: -5, ..valid() }).is_some());
    }

    #[test]
    fn thong_diep_loi_khong_bao_gio_lo_api_key() {
        let s = AppSettings { api_key: "SIEU-BI-MAT".into(), rotate_after_seconds: 9999, ..AppSettings::default() };
        let e = validate(&s).unwrap();
        assert!(!e.contains("SIEU-BI-MAT"));
    }

    #[test]
    fn speak_mac_dinh_co_mic_la_hop_le() {
        let s = with_speak(SpeakSettings { capture_device_match: "Microphone (AB13X".into(), ..SpeakSettings::default() });
        assert_eq!(validate(&s), None);
    }

    #[test]
    fn speak_output_trung_capture_chieu_nghe_la_vong_lap_cheo() {
        let s = with_speak(SpeakSettings {
            capture_device_match: "Microphone".into(),
            output_device_match: "CABLE".into(),
            ..SpeakSettings::default()
        });
        let e = validate(&s).unwrap();
        assert!(e.contains("speak.output.deviceMatch"), "{e}");
    }

    #[test]
    fn speak_tail_ms_am_bi_tu_choi() {
        let s = with_speak(SpeakSettings {
            capture_device_match: "Microphone".into(),
            push_to_talk_tail_ms: -1,
            push_to_talk_key: keys::parse_key("F8").unwrap(),
            ..SpeakSettings::default()
        });
        assert!(validate(&s).unwrap().contains("speak.pushToTalk.tailMs"));
    }
}
