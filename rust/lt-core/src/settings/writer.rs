//! Sửa vài trường trong settings.json và giữ nguyên mọi thứ còn lại.
//!
//! Cố ý vá cây JSON chứ KHÔNG tuần tự hoá `AppSettings` ngược ra file: file này là của người dùng,
//! nó chứa apiKey và có thể chứa khoá mà bản này chưa biết. Comment trong file sẽ mất khi ghi,
//! giống bản C#.

use serde_json::{Map, Value};

use super::parse_tree;

/// Đặt mỗi `(đường dẫn chấm, giá trị)` vào cây rồi trả JSON mới (thụt lề). Đoạn cuối của đường
/// dẫn là khoá; các đoạn trước là đối tượng lồng, chưa có (hoặc không phải object) thì tạo mới.
pub fn patch(json: &str, edits: &[(&str, Value)]) -> Result<String, String> {
    let mut tree = parse_tree(json)?;
    let root = tree.as_object_mut().ok_or("settings.json phải là một đối tượng JSON.")?;

    for (path, value) in edits {
        let mut parts: Vec<&str> = path.split('.').collect();
        let last = parts.pop().unwrap_or_default();
        let mut target = &mut *root;
        for part in parts {
            target = child_object(target, part);
        }
        let key = existing_key(target, last);
        target.insert(key, value.clone());
    }

    serde_json::to_string_pretty(&tree).map_err(|e| e.to_string())
}

pub fn patch_device_match(json: &str, section: &str, device_name: &str) -> Result<String, String> {
    patch(json, &[(&format!("{section}.deviceMatch"), Value::String(device_name.to_owned()))])
}

/// Tên khoá đang có, so KHÔNG phân biệt hoa thường — loader đọc cũng không phân biệt, nên thêm
/// "capture" khi file đã có "Capture" sẽ tạo hai khoá cùng nghĩa và may rủi cái nào thắng.
fn existing_key(obj: &Map<String, Value>, name: &str) -> String {
    obj.keys().find(|k| k.eq_ignore_ascii_case(name)).cloned().unwrap_or_else(|| name.to_owned())
}

fn child_object<'a>(parent: &'a mut Map<String, Value>, name: &str) -> &'a mut Map<String, Value> {
    let key = existing_key(parent, name);
    let slot = parent.entry(key).or_insert_with(|| Value::Object(Map::new()));
    if !slot.is_object() {
        *slot = Value::Object(Map::new());
    }
    slot.as_object_mut().expect("vừa đảm bảo là object")
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::settings::from_json;
    use serde_json::{json, Value};

    const DAY: &str = r#"
        {
          "apiKey": "BI-MAT-KHONG-DUOC-MAT",
          "targetLanguageCode": "vi",
          "capture": { "deviceMatch": "CABLE Input" },
          "output":  { "deviceMatch": "Headphones" },
          "khoaLaHoac": { "banNayChuaBiet": 42 }
        }"#;

    fn tree(s: &str) -> Value {
        serde_json::from_str(s).unwrap()
    }

    #[test]
    fn doi_duoc_mot_thiet_bi_ma_khong_lam_mat_gi_khac() {
        let sua = patch_device_match(DAY, "output", "Loa ngoai (Realtek)").unwrap();
        let s = from_json(&sua).unwrap();
        assert_eq!(s.output_device_match, "Loa ngoai (Realtek)");
        assert_eq!(s.api_key, "BI-MAT-KHONG-DUOC-MAT");
        assert_eq!(s.capture_device_match, "CABLE Input");
        assert!(sua.contains("banNayChuaBiet"));
    }

    #[test]
    fn thieu_han_muc_thi_tao_moi() {
        let sua = patch_device_match(r#"{"apiKey":"k"}"#, "capture", "CABLE Input").unwrap();
        let s = from_json(&sua).unwrap();
        assert_eq!(s.capture_device_match, "CABLE Input");
        assert_eq!(s.api_key, "k");
    }

    #[test]
    fn viet_hoa_khac_kieu_thi_sua_dung_khoa_do_chu_khong_them_khoa_thu_hai() {
        let sua = patch_device_match(r#"{"apiKey":"k","Output":{"DeviceMatch":"Headphones"}}"#, "output", "Loa ngoai").unwrap();
        assert_eq!(from_json(&sua).unwrap().output_device_match, "Loa ngoai");
        assert!(!sua.contains("\"output\""));
    }

    #[test]
    fn json_hong_thi_nem_ma_khong_nhac_lai_noi_dung_file() {
        let e = patch_device_match(r#"{"apiKey":"BI-MAT",,,"#, "output", "Loa").unwrap_err();
        assert!(!e.contains("BI-MAT"), "{e}");
    }

    #[test]
    fn tao_muc_long_khi_chua_co() {
        let json = r#"{ "apiKey": "BI-MAT-KHONG-DUOC-MAT", "capture": { "deviceMatch": "CABLE Input" } }"#;
        let root = tree(&patch_device_match(json, "speak.capture", "Microphone (X)").unwrap());
        assert_eq!(root["speak"]["capture"]["deviceMatch"], "Microphone (X)");
        assert_eq!(root["apiKey"], "BI-MAT-KHONG-DUOC-MAT");
        assert_eq!(root["capture"]["deviceMatch"], "CABLE Input");
    }

    #[test]
    fn giu_khoa_la_trong_muc_speak() {
        let json = r#"{ "speak": { "pushToTalk": { "key": "F9" }, "khoaLa": 1 } }"#;
        let root = tree(&patch_device_match(json, "speak.output", "CABLE-B Input").unwrap());
        assert_eq!(root["speak"]["output"]["deviceMatch"], "CABLE-B Input");
        assert_eq!(root["speak"]["pushToTalk"]["key"], "F9");
        assert_eq!(root["speak"]["khoaLa"], 1);
    }

    #[test]
    fn khong_phan_biet_hoa_thuong_o_ca_hai_cap() {
        let json = r#"{ "Speak": { "Capture": { "DeviceMatch": "cu" } } }"#;
        let root = tree(&patch_device_match(json, "speak.capture", "moi").unwrap());
        assert_eq!(root, json!({ "Speak": { "Capture": { "DeviceMatch": "moi" } } }));
    }

    #[test]
    fn patch_nhieu_truong_mot_lan() {
        let sua = patch(r#"{"apiKey":"a","x":1}"#, &[("apiKey", json!("b")), ("gate.threshold", json!(0.01))]).unwrap();
        let root = tree(&sua);
        assert_eq!(root["apiKey"], "b");
        assert_eq!(root["gate"]["threshold"], 0.01);
        assert_eq!(root["x"], 1);
    }

    #[test]
    fn giu_thu_tu_khoa() {
        let sua = patch(r#"{"b":1,"a":2}"#, &[("b", json!(3))]).unwrap();
        assert!(sua.find("\"b\"").unwrap() < sua.find("\"a\"").unwrap(), "{sua}");
    }

    #[test]
    fn goc_khong_phai_object_thi_loi() {
        assert!(patch("[1]", &[("apiKey", json!("k"))]).is_err());
    }

    #[test]
    fn doc_duoc_file_co_comment_va_bom() {
        let sua = patch("\u{feff}{ // c\n \"apiKey\":\"a\", }", &[("apiKey", json!("b"))]).unwrap();
        assert_eq!(tree(&sua)["apiKey"], "b");
    }
}
