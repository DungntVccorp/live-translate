//! LiveTranslate — cửa sổ iced. `settings.json` và thư mục `logs` nằm cạnh exe.
//!
//!   live-translate.exe                         mở cửa sổ
//!   live-translate.exe --probe [match] [giây]  đo thiết bị, ghi probe-result.txt, không mở cửa sổ

#![windows_subsystem = "windows"]

mod app;
mod settings_screen;
mod transcript;

use std::path::{Path, PathBuf};
use std::time::Duration;

use lt_core::audio::{self, probe, Flow};

/// Nội dung y hệt `settings.json` ship cùng bản C#.
const DEFAULT_SETTINGS: &str = r#"{
  "apiKey": "",

  "model": "models/gemini-3.5-live-translate-preview",
  "targetLanguageCode": "vi",
  "echoTargetLanguage": true,

  "capture": { "deviceMatch": "CABLE Input (VB-Audio Virtual Cable)" },
  "output":  { "deviceMatch": "Headphones" },

  "gate":    { "threshold": 0.005, "hangoverMs": 600 },
  "session": { "rotateAfterSeconds": 510 }
}
"#;

fn exe_dir() -> PathBuf {
    std::env::current_exe()
        .ok()
        .and_then(|p| p.parent().map(Path::to_path_buf))
        .unwrap_or_else(|| PathBuf::from("."))
}

fn main() -> iced::Result {
    let dir = exe_dir();
    let args: Vec<String> = std::env::args().skip(1).collect();
    if args.first().is_some_and(|a| a == "--probe") {
        run_probe(&dir, &args[1..]);
        return Ok(());
    }

    let settings_path = dir.join("settings.json");
    if !settings_path.exists() {
        // Không ghi được (thư mục chỉ đọc) thì cửa sổ sẽ báo lỗi đọc file — không chặn ở đây.
        let _ = std::fs::write(&settings_path, DEFAULT_SETTINGS);
    }
    app::run(settings_path, dir.join("logs"))
}

/// Đường chẩn đoán dòng lệnh: phải chạy xong và thoát mà không cần ai bấm nút, nên ghi ra file
/// chứ KHÔNG hiện hộp thoại.
fn run_probe(dir: &Path, args: &[String]) {
    let pattern = args.first().map(String::as_str).unwrap_or("CABLE Input");
    let seconds = args.get(1).and_then(|s| s.parse().ok()).unwrap_or(12u64);
    let text = match audio::find(Flow::Render, pattern) {
        Err(audio::FindError::NotFound { available }) => {
            format!("Không tìm thấy thiết bị khớp \"{pattern}\".\n\nĐang có:\n  {}\n", available.join("\n  "))
        }
        Err(audio::FindError::Os(e)) => format!("Không liệt kê được thiết bị âm thanh: {e}\n"),
        Ok(device) => match probe::measure(device, Duration::from_secs(seconds)) {
            Ok(r) => r.report(seconds),
            Err(e) => format!("Đo thất bại: {e}\n"),
        },
    };
    let mut bytes = vec![0xEF, 0xBB, 0xBF];
    bytes.extend_from_slice(text.as_bytes());
    let _ = std::fs::write(dir.join("probe-result.txt"), bytes);
}
