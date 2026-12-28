//! Dựng và đọc tin nhắn của Gemini Live API.
//!
//! TOÀN BỘ kiến thức giao thức nằm ở đây, có chủ ý: model là bản preview, tên và hình dạng cấu
//! hình đều có thể đổi, và tập trung một chỗ nghĩa là chỗ phải sửa chỉ có một.
//!
//! Hai điểm TRÁI TÀI LIỆU chính thức, mua bằng lỗi server thật — đừng "sửa cho đúng doc":
//! 1. `inputAudioTranscription` / `outputAudioTranscription` nằm ở cấp `setup`, KHÔNG trong
//!    `generationConfig`. Đặt sai chỗ: 1007 InvalidPayloadData.
//! 2. Base64 không được escape `+` (bản C# phải dùng encoder relaxed; serde_json vốn không escape).

use base64::engine::general_purpose::STANDARD;
use base64::Engine as _;
use serde_json::{json, Value};

/// Đặc tả API: chỉ MỘT model hỗ trợ `translationConfig`. Người dùng đổi được qua khoá `model`.
pub const DEFAULT_MODEL: &str = "models/gemini-3.5-live-translate-preview";

/// API bắt buộc: PCM 16-bit mono little-endian ở tần số này.
pub const WIRE_RATE: u32 = 16_000;

/// API trả về ở tần số khác hẳn đầu vào.
pub const BACK_RATE: u32 = 24_000;

/// 100ms ở 16kHz mono 16-bit — nhịp chunk tài liệu API khuyến nghị.
pub const CHUNK_BYTES: usize = 3200;

const ENDPOINT: &str = "wss://generativelanguage.googleapis.com/ws/\
                        google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";

/// Những gì một frame từ server mang tới. Trường nào không có thì None.
#[derive(Debug, Default, PartialEq)]
pub struct ServerEvent {
    pub setup_complete: bool,
    pub input_transcript: Option<String>,
    pub input_language: Option<String>,
    pub output_transcript: Option<String>,
    pub audio: Option<Vec<u8>>,
    pub resumption_handle: Option<String>,
    pub go_away_time_left: Option<String>,
}

/// API key LUÔN đi qua `?key=`. KHÔNG đoán dạng key theo tiền tố: key `AQ.A…` mà đưa vào
/// `?access_token=` thì server trả 1008.
pub fn build_url(api_key: &str) -> String {
    let escaped: String = api_key
        .bytes()
        .map(|b| match b {
            b'A'..=b'Z' | b'a'..=b'z' | b'0'..=b'9' | b'-' | b'_' | b'.' | b'~' => (b as char).to_string(),
            _ => format!("%{b:02X}"),
        })
        .collect();
    format!("{ENDPOINT}?key={escaped}")
}

pub fn setup(model: &str, target_language_code: &str, echo_target_language: bool, resume_handle: Option<&str>) -> String {
    let mut setup = json!({
        "model": model,
        "generationConfig": {
            "responseModalities": ["AUDIO"],
            "translationConfig": {
                "targetLanguageCode": target_language_code,
                "echoTargetLanguage": echo_target_language,
            },
        },
        // Ở CẤP SETUP. Xem đầu file.
        "inputAudioTranscription": {},
        "outputAudioTranscription": {},
    });
    // Chỉ gắn khi thực sự có handle: hình dạng không có trường này đã được server chấp nhận.
    if let Some(handle) = resume_handle.filter(|h| !h.is_empty()) {
        setup["sessionResumption"] = json!({ "handle": handle });
    }
    json!({ "setup": setup }).to_string()
}

pub fn audio_chunk(pcm16: &[u8]) -> String {
    json!({
        "realtimeInput": {
            "audio": {
                "data": STANDARD.encode(pcm16),
                "mimeType": format!("audio/pcm;rate={WIRE_RATE}"),
            }
        }
    })
    .to_string()
}

/// Lỗi nếu JSON hỏng. Người gọi quyết định bỏ qua hay không.
pub fn parse(json: &str) -> Result<ServerEvent, serde_json::Error> {
    let root: Value = serde_json::from_str(json)?;
    let text = |v: &Value| v.as_str().map(str::to_owned);

    let content = &root["serverContent"];
    let input = &content["inputTranscription"];

    Ok(ServerEvent {
        setup_complete: root.get("setupComplete").is_some(),
        // Có goAway mà không kèm timeLeft vẫn là tín hiệu: chuỗi rỗng chứ không phải None.
        go_away_time_left: root.get("goAway").map(|g| match g.get("timeLeft") {
            Some(Value::String(s)) => s.clone(),
            Some(other) => other.to_string(),
            None => String::new(),
        }),
        resumption_handle: text(&root["sessionResumptionUpdate"]["newHandle"]).filter(|h| !h.is_empty()),
        input_transcript: text(&input["text"]),
        input_language: text(&input["languageCode"]),
        output_transcript: text(&content["outputTranscription"]["text"]),
        audio: read_audio(content),
    })
}

/// Một frame có thể mang nhiều part. Nối theo đúng thứ tự, sai thứ tự là méo tiếng.
fn read_audio(content: &Value) -> Option<Vec<u8>> {
    let mut buffer = Vec::new();
    for part in content["modelTurn"]["parts"].as_array()? {
        if let Some(data) = part["inlineData"]["data"].as_str().filter(|d| !d.is_empty()) {
            // Base64 hỏng trong một part: bỏ part đó, không giết frame.
            if let Ok(bytes) = STANDARD.decode(data) {
                buffer.extend_from_slice(&bytes);
            }
        }
    }
    (!buffer.is_empty()).then_some(buffer)
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::Value;

    fn setup_body(handle: Option<&str>, model: &str) -> Value {
        let v: Value = serde_json::from_str(&setup(model, "vi", true, handle)).unwrap();
        v["setup"].clone()
    }

    fn default_setup() -> Value {
        setup_body(None, "models/gemini-3.5-live-translate-preview")
    }

    fn b64(s: &str) -> Vec<u8> {
        base64::engine::general_purpose::STANDARD.decode(s).unwrap()
    }

    #[test]
    fn setup_dung_ten_model_da_do_duoc() {
        assert_eq!(default_setup()["model"], DEFAULT_MODEL);
    }

    #[test]
    fn setup_goi_ten_model_nguoi_dung_da_chon() {
        assert_eq!(setup_body(None, "models/le-model-moi")["model"], "models/le-model-moi");
    }

    #[test]
    fn hai_truong_transcription_nam_o_cap_setup_khong_trong_generation_config() {
        let s = default_setup();
        assert!(s.get("inputAudioTranscription").is_some());
        assert!(s.get("outputAudioTranscription").is_some());
        let gen = &s["generationConfig"];
        assert!(gen.get("inputAudioTranscription").is_none());
        assert!(gen.get("outputAudioTranscription").is_none());
    }

    #[test]
    fn setup_chi_xin_mot_phuong_thuc_tra_ve_la_audio() {
        assert_eq!(default_setup()["generationConfig"]["responseModalities"], serde_json::json!(["AUDIO"]));
    }

    #[test]
    fn setup_mang_dung_cau_hinh_dich() {
        let cfg = &default_setup()["generationConfig"]["translationConfig"];
        assert_eq!(cfg["targetLanguageCode"], "vi");
        assert_eq!(cfg["echoTargetLanguage"], true);
    }

    #[test]
    fn khong_co_handle_thi_khong_gan_session_resumption() {
        assert!(default_setup().get("sessionResumption").is_none());
    }

    #[test]
    fn chuoi_rong_cung_tinh_la_khong_co_handle() {
        assert!(setup_body(Some(""), DEFAULT_MODEL).get("sessionResumption").is_none());
    }

    #[test]
    fn co_handle_thi_gan_vao_session_resumption() {
        assert_eq!(setup_body(Some("abc123"), DEFAULT_MODEL)["sessionResumption"]["handle"], "abc123");
    }

    #[test]
    fn audio_chunk_mang_dung_mime_type_va_du_lieu() {
        let v: Value = serde_json::from_str(&audio_chunk(&[1, 2, 3, 4])).unwrap();
        let audio = &v["realtimeInput"]["audio"];
        assert_eq!(audio["mimeType"], "audio/pcm;rate=16000");
        assert_eq!(b64(audio["data"].as_str().unwrap()), vec![1, 2, 3, 4]);
    }

    #[test]
    fn audio_chunk_chi_gui_dung_so_byte_duoc_yeu_cau() {
        // Bản Rust nhận slice: "đúng số byte" là việc của người cắt slice.
        let pcm = [1u8, 2, 3, 4, 9, 9, 9, 9];
        let v: Value = serde_json::from_str(&audio_chunk(&pcm[..4])).unwrap();
        assert_eq!(b64(v["realtimeInput"]["audio"]["data"].as_str().unwrap()), vec![1, 2, 3, 4]);
    }

    #[test]
    fn audio_chunk_khong_escape_dau_cong_trong_base64() {
        let json = audio_chunk(&[0xFB, 0xFF]);
        assert!(!json.contains("\\u002B") && !json.contains("\\u002b"));
        assert!(json.contains("+/8="));
    }

    #[test]
    fn parse_doc_duoc_setup_complete() {
        assert!(parse(r#"{"setupComplete":{}}"#).unwrap().setup_complete);
    }

    #[test]
    fn parse_doc_duoc_go_away_kem_time_left() {
        let ev = parse(r#"{"goAway":{"timeLeft":"50s"}}"#).unwrap();
        assert_eq!(ev.go_away_time_left.as_deref(), Some("50s"));
    }

    #[test]
    fn parse_doc_duoc_go_away_khong_kem_time_left() {
        assert!(parse(r#"{"goAway":{}}"#).unwrap().go_away_time_left.is_some());
    }

    #[test]
    fn parse_doc_duoc_handle_noi_lai() {
        let ev = parse(r#"{"sessionResumptionUpdate":{"newHandle":"h-42"}}"#).unwrap();
        assert_eq!(ev.resumption_handle.as_deref(), Some("h-42"));
    }

    #[test]
    fn handle_rong_thi_coi_nhu_khong_co() {
        let ev = parse(r#"{"sessionResumptionUpdate":{"newHandle":""}}"#).unwrap();
        assert!(ev.resumption_handle.is_none());
    }

    #[test]
    fn parse_doc_duoc_transcript_hai_chieu() {
        let ev = parse(
            r#"{"serverContent":{
              "inputTranscription":{"text":"heavy load,","languageCode":"en"},
              "outputTranscription":{"text":"khi tải nặng,"}}}"#,
        )
        .unwrap();
        assert_eq!(ev.input_transcript.as_deref(), Some("heavy load,"));
        assert_eq!(ev.input_language.as_deref(), Some("en"));
        assert_eq!(ev.output_transcript.as_deref(), Some("khi tải nặng,"));
    }

    #[test]
    fn parse_doc_duoc_audio_tu_model_turn() {
        let ev = parse(r#"{"serverContent":{"modelTurn":{"parts":[{"inlineData":{"data":"AQID"}}]}}}"#).unwrap();
        assert_eq!(ev.audio, Some(vec![1, 2, 3]));
    }

    #[test]
    fn nhieu_part_thi_noi_audio_lai_theo_dung_thu_tu() {
        let ev = parse(
            r#"{"serverContent":{"modelTurn":{"parts":[
              {"inlineData":{"data":"AQID"}},
              {"inlineData":{"data":"BAUG"}}]}}}"#,
        )
        .unwrap();
        assert_eq!(ev.audio, Some(vec![1, 2, 3, 4, 5, 6]));
    }

    #[test]
    fn part_khong_co_inline_data_thi_bo_qua_chu_khong_nem() {
        let ev = parse(r#"{"serverContent":{"modelTurn":{"parts":[{"text":"xin chào"}]}}}"#).unwrap();
        assert!(ev.audio.is_none());
    }

    #[test]
    fn part_base64_hong_thi_bo_part_do_giu_part_lanh() {
        let ev = parse(
            r#"{"serverContent":{"modelTurn":{"parts":[
              {"inlineData":{"data":"@@@"}},
              {"inlineData":{"data":"BAUG"}}]}}}"#,
        )
        .unwrap();
        assert_eq!(ev.audio, Some(vec![4, 5, 6]));
    }

    #[test]
    fn frame_khong_hieu_thi_tra_ve_su_kien_rong() {
        assert_eq!(parse(r#"{"somethingNew":{"x":1}}"#).unwrap(), ServerEvent::default());
    }

    #[test]
    fn json_hong_thi_tra_loi() {
        assert!(parse("{khong phai json").is_err());
    }

    // --- URL (LiveSessionUrlTests) ---

    #[test]
    fn dung_dung_endpoint_bidi_generate_content_cua_v1beta() {
        assert!(build_url("k").starts_with(
            "wss://generativelanguage.googleapis.com/ws/\
             google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent"
        ));
    }

    #[test]
    fn key_dang_aiza_di_qua_tham_so_key() {
        assert!(build_url("AIzaABC").contains("?key=AIzaABC"));
    }

    #[test]
    fn key_dang_aq_cung_di_qua_tham_so_key() {
        assert!(build_url("AQ.ABC").contains("?key=AQ.ABC"));
    }

    #[test]
    fn khong_bao_gio_dung_access_token() {
        assert!(!build_url("AQ.ABC").contains("access_token"));
    }

    #[test]
    fn key_co_ky_tu_dac_biet_duoc_escape() {
        assert!(build_url("a+b").contains("a%2Bb"));
    }
}
