//! Cấu hình: nạp `settings.json` (cho phép comment, dấu phẩy thừa, BOM, khoá không phân biệt hoa
//! thường), kiểm, áp chiều nói. Thông điệp lỗi KHÔNG BAO GIỜ chứa apiKey hay nội dung file: chúng
//! đi ra giao diện và ra log.

pub mod keys;
pub mod validate;
pub mod writer;

use std::path::Path;

use serde_json::{Map, Value};

pub use keys::PushKey;

use crate::protocol::DEFAULT_MODEL;

/// Cấu hình đã nạp và đã kiểm, dạng phẳng.
#[derive(Debug, Clone, PartialEq)]
pub struct AppSettings {
    pub api_key: String,
    pub model: String,
    pub target_language_code: String,
    pub echo_target_language: bool,
    pub capture_device_match: String,
    pub output_device_match: String,
    pub gate_threshold: f32,
    pub gate_hangover_ms: i32,
    pub rotate_after_seconds: i32,
    /// None = không có mục `speak`: nút "Bật" của thẻ Nói bị mờ.
    pub speak: Option<SpeakSettings>,
}

/// Mục `speak`. `apiKey`, `model` và `session.rotateAfterSeconds` KHÔNG nằm đây: hai chiều dùng chung.
#[derive(Debug, Clone, PartialEq)]
pub struct SpeakSettings {
    pub target_language_code: String,
    pub echo_target_language: bool,
    pub capture_device_match: String,
    pub output_device_match: String,
    pub push_to_talk_key: PushKey,
    pub push_to_talk_tail_ms: i32,
    pub gate_threshold: f32,
    pub gate_hangover_ms: i32,
}

impl Default for AppSettings {
    /// Cũng là thứ được ship trong settings.json. Mọi hằng số đều là số đo trên máy đích.
    fn default() -> Self {
        Self {
            api_key: String::new(),
            model: DEFAULT_MODEL.into(),
            target_language_code: "vi".into(),
            echo_target_language: true,
            capture_device_match: "CABLE Input (VB-Audio Virtual Cable)".into(),
            output_device_match: "Headphones".into(),
            gate_threshold: 0.005,
            gate_hangover_ms: 600,
            rotate_after_seconds: 510,
            speak: None,
        }
    }
}

impl Default for SpeakSettings {
    /// Mic cố ý rỗng — tên mic khác nhau trên mỗi máy, đoán sai là dịch nhầm thiết bị. Gate bằng 0:
    /// phím là tín hiệu chính.
    fn default() -> Self {
        Self {
            target_language_code: "ja".into(),
            echo_target_language: true,
            capture_device_match: String::new(),
            output_device_match: "Hi-Fi Cable Input (VB-Audio Hi-Fi Cable)".into(),
            push_to_talk_key: PushKey { name: "F8".into(), vk: 0x77 },
            push_to_talk_tail_ms: 300,
            gate_threshold: 0.0,
            gate_hangover_ms: 0,
        }
    }
}

impl SpeakSettings {
    /// Bản `AppSettings` cho engine chiều nói: trường chiều nói đè lên, trường dùng chung giữ nguyên.
    pub fn apply_to(&self, shared: &AppSettings) -> AppSettings {
        AppSettings {
            target_language_code: self.target_language_code.clone(),
            echo_target_language: self.echo_target_language,
            capture_device_match: self.capture_device_match.clone(),
            output_device_match: self.output_device_match.clone(),
            gate_threshold: self.gate_threshold,
            gate_hangover_ms: self.gate_hangover_ms,
            speak: None,
            ..shared.clone()
        }
    }
}

/// Khoá theo tên, KHÔNG phân biệt hoa thường (bản C# đọc với PropertyNameCaseInsensitive).
pub fn get_ci<'a>(obj: &'a Map<String, Value>, name: &str) -> Option<&'a Value> {
    obj.iter().find(|(k, _)| k.eq_ignore_ascii_case(name)).map(|(_, v)| v)
}

/// Đọc cây JSON: bỏ BOM, cho phép comment và dấu phẩy thừa. Lỗi KHÔNG nhắc lại nội dung file.
pub fn parse_tree(text: &str) -> Result<Value, String> {
    let text = text.strip_prefix('\u{feff}').unwrap_or(text);
    let options = jsonc_parser::ParseOptions {
        allow_comments: true,
        allow_trailing_commas: true,
        allow_loose_object_property_names: false,
        ..Default::default()
    };
    match jsonc_parser::parse_to_serde_value(text, &options) {
        Ok(Some(v)) => Ok(v),
        Ok(None) => Ok(Value::Object(Map::new())),
        Err(e) => {
            let line = text[..e.range().start.min(text.len())].matches('\n').count() + 1;
            Err(format!("settings.json không phải JSON hợp lệ (dòng {line})."))
        }
    }
}

pub fn load(path: &Path) -> Result<AppSettings, String> {
    let text = std::fs::read_to_string(path)
        .map_err(|_| format!("Không đọc được settings.json tại {}.", path.display()))?;
    from_json(&text)
}

pub fn from_json(text: &str) -> Result<AppSettings, String> {
    let tree = parse_tree(text)?;
    let root = tree.as_object().ok_or("settings.json phải là một đối tượng JSON.")?;
    let r = Reader { root };
    let d = AppSettings::default();

    let settings = AppSettings {
        api_key: r.string("apiKey")?.unwrap_or(d.api_key),
        model: r.string("model")?.unwrap_or(d.model),
        target_language_code: r.string("targetLanguageCode")?.unwrap_or(d.target_language_code),
        echo_target_language: r.boolean("echoTargetLanguage")?.unwrap_or(d.echo_target_language),
        capture_device_match: r.string("capture.deviceMatch")?.unwrap_or(d.capture_device_match),
        output_device_match: r.string("output.deviceMatch")?.unwrap_or(d.output_device_match),
        gate_threshold: r.float("gate.threshold")?.unwrap_or(d.gate_threshold),
        gate_hangover_ms: r.int("gate.hangoverMs")?.unwrap_or(d.gate_hangover_ms),
        rotate_after_seconds: r.int("session.rotateAfterSeconds")?.unwrap_or(d.rotate_after_seconds),
        speak: match r.get("speak") {
            Some(Value::Object(_)) => Some(read_speak(&r)?),
            Some(Value::Null) | None => None,
            Some(_) => return Err(wrong_type("speak")),
        },
    };

    match validate::validate(&settings) {
        Some(e) => Err(e),
        None => Ok(settings),
    }
}

fn read_speak(r: &Reader) -> Result<SpeakSettings, String> {
    let d = SpeakSettings::default();
    Ok(SpeakSettings {
        target_language_code: r.string("speak.targetLanguageCode")?.unwrap_or(d.target_language_code),
        echo_target_language: r.boolean("speak.echoTargetLanguage")?.unwrap_or(d.echo_target_language),
        capture_device_match: r.string("speak.capture.deviceMatch")?.unwrap_or(d.capture_device_match),
        output_device_match: r.string("speak.output.deviceMatch")?.unwrap_or(d.output_device_match),
        push_to_talk_key: match r.string("speak.pushToTalk.key")? {
            Some(name) => keys::parse_key(&name).ok_or_else(|| bad_key(&name))?,
            None => d.push_to_talk_key,
        },
        push_to_talk_tail_ms: r.int("speak.pushToTalk.tailMs")?.unwrap_or(d.push_to_talk_tail_ms),
        gate_threshold: r.float("speak.gate.threshold")?.unwrap_or(d.gate_threshold),
        gate_hangover_ms: r.int("speak.gate.hangoverMs")?.unwrap_or(d.gate_hangover_ms),
    })
}

/// Gộp hai thông điệp của bản C# (tên không tồn tại / không phải phím đơn) làm một, vì bản Rust
/// loại cả hai ở cùng một chỗ.
fn bad_key(name: &str) -> String {
    format!(
        "speak.pushToTalk.key = \"{name}\" không dùng được. Chỉ nhận MỘT phím đơn có tên trong \
         System.Windows.Forms.Keys, ví dụ \"F8\" — không nhận tổ hợp Ctrl/Shift/Alt, không nhận \
         \"None\". {}",
        validate::KEY_NOT_SWALLOWED
    )
}

fn wrong_type(path: &str) -> String {
    format!("settings.json: {path} sai kiểu.")
}

/// Đọc theo đường dẫn chấm, không phân biệt hoa thường ở mọi cấp. Vắng hoặc `null` → `Ok(None)`.
struct Reader<'a> {
    root: &'a Map<String, Value>,
}

impl Reader<'_> {
    fn get(&self, path: &str) -> Option<&Value> {
        let mut parts = path.split('.');
        let mut current = get_ci(self.root, parts.next()?)?;
        for part in parts {
            current = get_ci(current.as_object()?, part)?;
        }
        Some(current).filter(|v| !v.is_null())
    }

    fn typed<T>(&self, path: &str, f: impl Fn(&Value) -> Option<T>) -> Result<Option<T>, String> {
        self.get(path).map(|v| f(v).ok_or_else(|| wrong_type(path))).transpose()
    }

    fn string(&self, path: &str) -> Result<Option<String>, String> {
        self.typed(path, |v| v.as_str().map(str::to_owned))
    }

    fn boolean(&self, path: &str) -> Result<Option<bool>, String> {
        self.typed(path, Value::as_bool)
    }

    fn float(&self, path: &str) -> Result<Option<f32>, String> {
        self.typed(path, |v| v.as_f64().map(|f| f as f32))
    }

    fn int(&self, path: &str) -> Result<Option<i32>, String> {
        self.typed(path, |v| v.as_i64().and_then(|i| i32::try_from(i).ok()))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const FULL: &str = r#"
        {
          "apiKey": "key-cua-toi",
          "model": "models/le-model-moi",
          "targetLanguageCode": "ja",
          "echoTargetLanguage": false,
          "capture": { "deviceMatch": "CABLE In 16ch" },
          "output":  { "deviceMatch": "Speakers" },
          "gate":    { "threshold": 0.02, "hangoverMs": 900 },
          "session": { "rotateAfterSeconds": 400 }
        }"#;

    const MIC: &str = r#"{ "speak": { "capture": { "deviceMatch": "Microphone (AB13X" } } }"#;

    fn with_key(key: &str) -> String {
        format!(r#"{{ "speak": {{ "capture": {{ "deviceMatch": "Microphone" }}, "pushToTalk": {{ "key": "{key}" }} }} }}"#)
    }

    fn approx(a: f32, b: f32) -> bool {
        (a - b).abs() < 1e-4
    }

    // --- SettingsLoaderTests ---

    #[test]
    fn doc_du_moi_truong() {
        let s = from_json(FULL).unwrap();
        assert_eq!(s.api_key, "key-cua-toi");
        assert_eq!(s.model, "models/le-model-moi");
        assert_eq!(s.target_language_code, "ja");
        assert!(!s.echo_target_language);
        assert_eq!(s.capture_device_match, "CABLE In 16ch");
        assert_eq!(s.output_device_match, "Speakers");
        assert!(approx(s.gate_threshold, 0.02));
        assert_eq!(s.gate_hangover_ms, 900);
        assert_eq!(s.rotate_after_seconds, 400);
    }

    #[test]
    fn file_rong_thi_dung_toan_bo_mac_dinh() {
        assert_eq!(from_json("{}").unwrap(), AppSettings::default());
    }

    #[test]
    fn thieu_mot_nhom_thi_ca_nhom_do_dung_mac_dinh() {
        let s = from_json(r#"{"apiKey":"k"}"#).unwrap();
        let d = AppSettings::default();
        assert_eq!(s.api_key, "k");
        assert_eq!(s.capture_device_match, d.capture_device_match);
        assert_eq!(s.gate_threshold, d.gate_threshold);
        assert_eq!(s.rotate_after_seconds, d.rotate_after_seconds);
    }

    #[test]
    fn thieu_mot_khoa_trong_nhom_thi_chi_khoa_do_dung_mac_dinh() {
        let s = from_json(r#"{"gate":{"hangoverMs":250}}"#).unwrap();
        assert_eq!(s.gate_hangover_ms, 250);
        assert_eq!(s.gate_threshold, AppSettings::default().gate_threshold);
    }

    #[test]
    fn so_thap_phan_doc_theo_chuan_json_khong_theo_locale() {
        assert!(approx(from_json(r#"{"gate":{"threshold":0.02}}"#).unwrap().gate_threshold, 0.02));
    }

    #[test]
    fn cau_hinh_khong_hop_le_thi_nem_kem_ly_do() {
        let e = from_json(r#"{"session":{"rotateAfterSeconds":600}}"#).unwrap_err();
        assert!(e.contains("540"), "{e}");
    }

    #[test]
    fn json_hong_thi_nem_kem_ly_do_doc_duoc() {
        let e = from_json("{hong").unwrap_err();
        assert!(e.contains("settings.json"), "{e}");
    }

    #[test]
    fn loi_json_hong_khong_lo_noi_dung_file() {
        let e = from_json(r#"{"apiKey":"SIEU-BI-MAT", hong}"#).unwrap_err();
        assert!(!e.contains("SIEU-BI-MAT"), "{e}");
    }

    // --- Bổ sung của bản Rust ---

    #[test]
    fn bom_utf8_van_nap_duoc() {
        assert_eq!(from_json("\u{feff}{\"apiKey\":\"k\"}").unwrap().api_key, "k");
    }

    #[test]
    fn comment_va_phay_thua_duoc_chap_nhan() {
        assert_eq!(from_json("{ // c\n \"apiKey\":\"k\", /* x */ }").unwrap().api_key, "k");
    }

    #[test]
    fn ten_khoa_khong_phan_biet_hoa_thuong() {
        let s = from_json(r#"{"APIKEY":"k","Capture":{"DEVICEMATCH":"X"}}"#).unwrap();
        assert_eq!(s.api_key, "k");
        assert_eq!(s.capture_device_match, "X");
    }

    #[test]
    fn sai_kieu_thi_bao_duong_dan_khoa() {
        let e = from_json(r#"{"gate":{"threshold":"x"}}"#).unwrap_err();
        assert!(e.contains("gate.threshold"), "{e}");
    }

    #[test]
    fn goc_khong_phai_object_thi_loi() {
        assert!(from_json("[1,2]").is_err());
    }

    // --- SpeakSettingsTests ---

    #[test]
    fn khong_co_speak_thi_speak_none() {
        assert!(from_json(r#"{ "apiKey": "k" }"#).unwrap().speak.is_none());
    }

    #[test]
    fn doc_du_moi_truong_cua_speak() {
        let s = from_json(
            r#"{
              "speak": {
                "targetLanguageCode": "en",
                "echoTargetLanguage": false,
                "capture": { "deviceMatch": "Microphone (AB13X" },
                "output":  { "deviceMatch": "CABLE-B Input" },
                "pushToTalk": { "key": "F9", "tailMs": 450 },
                "gate": { "threshold": 0.01, "hangoverMs": 200 }
              }
            }"#,
        )
        .unwrap();
        let sp = s.speak.unwrap();
        assert_eq!(sp.target_language_code, "en");
        assert!(!sp.echo_target_language);
        assert_eq!(sp.capture_device_match, "Microphone (AB13X");
        assert_eq!(sp.output_device_match, "CABLE-B Input");
        assert_eq!(sp.push_to_talk_key, keys::parse_key("F9").unwrap());
        assert_eq!(sp.push_to_talk_tail_ms, 450);
        assert!(approx(sp.gate_threshold, 0.01));
        assert_eq!(sp.gate_hangover_ms, 200);
    }

    #[test]
    fn vang_truong_thi_lay_mac_dinh_tru_mic() {
        let sp = from_json(MIC).unwrap().speak.unwrap();
        assert_eq!(
            sp,
            SpeakSettings { capture_device_match: "Microphone (AB13X".into(), ..SpeakSettings::default() }
        );
        assert_eq!(sp.push_to_talk_key.name, "F8");
        assert_eq!(sp.output_device_match, "Hi-Fi Cable Input (VB-Audio Hi-Fi Cable)");
    }

    #[test]
    fn speak_rong_thi_loi_vi_mic_khong_co_mac_dinh() {
        let e = from_json(r#"{ "speak": {} }"#).unwrap_err();
        assert!(e.contains("speak.capture.deviceMatch"), "{e}");
    }

    #[test]
    fn phim_sai_hoac_to_hop_thi_loi() {
        for key in ["F99", "Control", "F8, Shift", "None", "KeyCode", "7"] {
            let e = from_json(&with_key(key)).unwrap_err();
            assert!(e.contains("speak.pushToTalk.key"), "{key}: {e}");
            assert!(e.contains("KHÔNG bị nuốt"), "{key}: {e}");
        }
    }

    #[test]
    fn ten_phim_khong_phan_biet_hoa_thuong() {
        assert_eq!(from_json(&with_key("f9")).unwrap().speak.unwrap().push_to_talk_key.name, "F9");
    }

    #[test]
    fn tail_ms_am_thi_loi() {
        let json = r#"{ "speak": { "capture": { "deviceMatch": "Microphone" }, "pushToTalk": { "tailMs": -1 } } }"#;
        let e = from_json(json).unwrap_err();
        assert!(e.contains("speak.pushToTalk.tailMs"), "{e}");
    }

    #[test]
    fn apply_to_de_truong_chieu_noi_giu_truong_dung_chung() {
        let sp = SpeakSettings {
            target_language_code: "ja".into(),
            echo_target_language: false,
            capture_device_match: "Microphone".into(),
            output_device_match: "CABLE-A Input".into(),
            push_to_talk_key: keys::parse_key("F8").unwrap(),
            push_to_talk_tail_ms: 300,
            gate_threshold: 0.0,
            gate_hangover_ms: 0,
        };
        let shared = AppSettings { api_key: "k".into(), rotate_after_seconds: 300, speak: Some(sp.clone()), ..AppSettings::default() };
        let r = sp.apply_to(&shared);
        assert_eq!(r.target_language_code, "ja");
        assert!(!r.echo_target_language);
        assert_eq!(r.capture_device_match, "Microphone");
        assert_eq!(r.output_device_match, "CABLE-A Input");
        assert_eq!(r.gate_threshold, 0.0);
        assert_eq!(r.gate_hangover_ms, 0);
        assert_eq!(r.api_key, "k");
        assert_eq!(r.model, shared.model);
        assert_eq!(r.rotate_after_seconds, 300);
        assert!(r.speak.is_none());
    }
}
