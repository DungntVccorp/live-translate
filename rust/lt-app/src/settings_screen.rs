//! Màn ⚙ Cài đặt: form trên cây JSON của settings.json.
//!
//! Bấm Lưu chỉ vá những trường ĐÃ ĐỔI so với lúc mở màn: khoá đang vắng KHÔNG bị ghi thành giá
//! trị mặc định, để giữ phân biệt "không ghi" với "ghi đúng mặc định" — và để mặc định của bản sau
//! (như tên model preview) vẫn có tác dụng.

use serde_json::{Number, Value};

use lt_core::settings::{get_ci, AppSettings, SpeakSettings};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Kind {
    Text,
    Bool,
    Float,
    Int,
}

/// (đường dẫn chấm, nhãn, kiểu). Thứ tự này là thứ tự hiện trên màn.
pub const FIELDS: &[(&str, &str, Kind)] = &[
    ("apiKey", "API key", Kind::Text),
    ("model", "Model", Kind::Text),
    ("targetLanguageCode", "Ngôn ngữ đích (nghe)", Kind::Text),
    ("echoTargetLanguage", "Nhại lại khi đã là ngôn ngữ đích (nghe)", Kind::Bool),
    ("gate.threshold", "Ngưỡng cổng im lặng (0..1)", Kind::Float),
    ("gate.hangoverMs", "Giữ cổng mở thêm (ms)", Kind::Int),
    ("session.rotateAfterSeconds", "Xoay phiên sau (giây, < 540)", Kind::Int),
    ("speak.targetLanguageCode", "Ngôn ngữ đích (nói)", Kind::Text),
    ("speak.echoTargetLanguage", "Nhại lại khi đã là ngôn ngữ đích (nói)", Kind::Bool),
    ("speak.pushToTalk.key", "Phím giữ để nói", Kind::Text),
    ("speak.pushToTalk.tailMs", "Đuôi sau khi nhả phím (ms)", Kind::Int),
];

/// Giá trị dạng chữ của từng trường, cùng thứ tự với `FIELDS`.
#[derive(Debug, Clone, PartialEq)]
pub struct Form {
    pub fields: Vec<(&'static str, String)>,
}

pub fn kind_of(path: &str) -> Kind {
    FIELDS.iter().find(|(p, _, _)| *p == path).map_or(Kind::Text, |f| f.2)
}

fn default_text(path: &str) -> String {
    let (d, sp) = (AppSettings::default(), SpeakSettings::default());
    match path {
        "apiKey" => d.api_key,
        "model" => d.model,
        "targetLanguageCode" => d.target_language_code,
        "echoTargetLanguage" => d.echo_target_language.to_string(),
        "gate.threshold" => d.gate_threshold.to_string(),
        "gate.hangoverMs" => d.gate_hangover_ms.to_string(),
        "session.rotateAfterSeconds" => d.rotate_after_seconds.to_string(),
        "speak.targetLanguageCode" => sp.target_language_code,
        "speak.echoTargetLanguage" => sp.echo_target_language.to_string(),
        "speak.pushToTalk.key" => sp.push_to_talk_key.name,
        "speak.pushToTalk.tailMs" => sp.push_to_talk_tail_ms.to_string(),
        _ => String::new(),
    }
}

/// Đọc theo đường dẫn chấm, không phân biệt hoa thường ở mọi cấp (giống loader).
pub fn lookup<'a>(tree: &'a Value, path: &str) -> Option<&'a Value> {
    path.split('.').try_fold(tree, |node, part| get_ci(node.as_object()?, part))
}

pub fn form_from_tree(tree: &Value) -> Form {
    let fields = FIELDS
        .iter()
        .map(|&(path, _, _)| {
            let text = match lookup(tree, path) {
                Some(Value::String(s)) => s.clone(),
                Some(Value::Bool(b)) => b.to_string(),
                Some(Value::Number(n)) => n.to_string(),
                _ => default_text(path),
            };
            (path, text)
        })
        .collect();
    Form { fields }
}

#[cfg(test)]
pub fn value<'a>(form: &'a Form, path: &str) -> &'a str {
    form.fields.iter().find(|(p, _)| *p == path).map_or("", |(_, v)| v.as_str())
}

/// Những trường đã đổi, đổi sang đúng kiểu JSON. Chữ sai kiểu → lỗi kèm đường dẫn khoá.
pub fn changed(before: &Form, after: &Form) -> Result<Vec<(String, Value)>, String> {
    let mut out = Vec::new();
    for ((path, old), (_, new)) in before.fields.iter().zip(&after.fields) {
        if old == new {
            continue;
        }
        let raw = new.trim();
        let value = match kind_of(path) {
            Kind::Text => Value::String(new.clone()),
            Kind::Bool => Value::Bool(raw == "true"),
            Kind::Int => raw
                .parse::<i64>()
                .map(Value::from)
                .map_err(|_| format!("{path}: phải là số nguyên."))?,
            Kind::Float => raw
                .parse::<f64>()
                .ok()
                .and_then(Number::from_f64)
                .map(Value::Number)
                .ok_or(format!("{path}: phải là số (dùng dấu chấm, ví dụ 0.005)."))?,
        };
        out.push((path.to_string(), value));
    }
    Ok(out)
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    fn edit(form: &Form, path: &str, value: &str) -> Form {
        let mut f = form.clone();
        f.fields.iter_mut().find(|(p, _)| *p == path).unwrap().1 = value.into();
        f
    }

    #[test]
    fn khong_doi_gi_thi_khong_ghi_gi() {
        let f = form_from_tree(&json!({"apiKey": "k"}));
        assert_eq!(changed(&f, &f).unwrap(), vec![]);
    }

    #[test]
    fn chi_tra_truong_da_doi() {
        let f = form_from_tree(&json!({"apiKey": "k"}));
        assert_eq!(changed(&f, &edit(&f, "apiKey", "k2")).unwrap(), vec![("apiKey".to_owned(), json!("k2"))]);
    }

    #[test]
    fn doi_kieu_dung() {
        let f = form_from_tree(&json!({}));
        let after = edit(&edit(&edit(&f, "gate.threshold", "0.01"), "echoTargetLanguage", "false"), "session.rotateAfterSeconds", "500");
        let c = changed(&f, &after).unwrap();
        assert!(c.contains(&("gate.threshold".to_owned(), json!(0.01))), "{c:?}");
        assert!(c.contains(&("echoTargetLanguage".to_owned(), json!(false))), "{c:?}");
        assert!(c.contains(&("session.rotateAfterSeconds".to_owned(), json!(500))), "{c:?}");
    }

    #[test]
    fn chu_sai_kieu_thi_loi() {
        let f = form_from_tree(&json!({}));
        let e = changed(&f, &edit(&f, "gate.hangoverMs", "abc")).unwrap_err();
        assert!(e.contains("gate.hangoverMs"), "{e}");
    }

    #[test]
    fn khoa_vang_dien_mac_dinh_nhung_khong_bi_ghi() {
        let f = form_from_tree(&json!({}));
        assert_eq!(value(&f, "model"), lt_core::protocol::DEFAULT_MODEL);
        assert_eq!(value(&f, "speak.pushToTalk.key"), "F8");
        assert!(changed(&f, &f).unwrap().is_empty());
    }

    #[test]
    fn doc_khoa_khong_phan_biet_hoa_thuong() {
        let f = form_from_tree(&json!({"Gate": {"Threshold": 0.02}, "SPEAK": {"pushToTalk": {"key": "F9"}}}));
        assert_eq!(value(&f, "gate.threshold"), "0.02");
        assert_eq!(value(&f, "speak.pushToTalk.key"), "F9");
    }

    #[test]
    fn so_nguyen_am_van_doc_duoc() {
        // Để luật kiểm của loader báo "không được âm", không phải lỗi kiểu ở form.
        let f = form_from_tree(&json!({}));
        assert_eq!(changed(&f, &edit(&f, "gate.hangoverMs", "-1")).unwrap(), vec![("gate.hangoverMs".to_owned(), json!(-1))]);
    }
}
