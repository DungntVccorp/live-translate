//! Binary console phục vụ phát triển, KHÔNG ship: chạy thật lõi trước khi có giao diện.
//!
//!   lt-cli devices
//!   lt-cli probe [match="CABLE Input"] [seconds=12]
//!   lt-cli loop <capture-match> <output-match> [--mic]

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;
use std::time::{Duration, Instant};

use lt_core::audio::{self, probe, CaptureSource, Flow, StreamPlayer};

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let result = match args.first().map(String::as_str) {
        Some("devices") => devices(),
        Some("probe") => probe_cmd(&args[1..]),
        Some("loop") => loop_cmd(&args[1..]),
        Some("selftest") => selftest(args.get(1).map(String::as_str).unwrap_or("Hi-Fi Cable Input")),
        Some("play") => play(&args[1..]),
        Some(d @ ("listen" | "speak")) => translate(d == "speak", &args[1..]),
        _ => Err("Dùng: lt-cli devices | probe [match] [giây] | loop <bắt> <phát> [--mic] | selftest [thiết bị phát]\n\
                  \x20     | play <file.wav 24kHz mono 16-bit> <thiết bị phát>\n\
                  \x20     | listen|speak [settings.json] [--rotate GIÂY] [--seconds GIÂY]"
            .into()),
    };
    if let Err(e) = result {
        eprintln!("{e}");
        std::process::exit(1);
    }
}

fn devices() -> Result<(), String> {
    for (title, flow) in [("Phát (Render)", Flow::Render), ("Thu (Capture)", Flow::Capture)] {
        println!("{title}:");
        for name in audio::list_names(flow)? {
            println!("  {name}");
        }
    }
    Ok(())
}

fn find(flow: Flow, key: &str, pattern: &str) -> Result<audio::Device, String> {
    audio::find(flow, pattern).map_err(|e| match e {
        audio::FindError::NotFound { available } => audio::not_found_message(key, pattern, &available),
        audio::FindError::Os(e) => e,
    })
}

fn probe_cmd(args: &[String]) -> Result<(), String> {
    let pattern = args.first().map(String::as_str).unwrap_or("CABLE Input");
    let seconds: u64 = args.get(1).map(|s| s.parse().map_err(|_| "số giây không hợp lệ")).transpose()?.unwrap_or(12);
    let device = find(Flow::Render, "match", pattern)?;
    let result = probe::measure(device, Duration::from_secs(seconds))?;
    print!("{}", result.report(seconds));
    Ok(())
}

/// Bắt từ một thiết bị rồi phát thẳng ra thiết bị khác trong 10 giây: nghe tận tai rằng cả hai
/// nửa đường âm thanh đều đúng (không méo, không sai cao độ), và rút thiết bị thì báo lỗi.
fn loop_cmd(args: &[String]) -> Result<(), String> {
    let [capture_match, output_match, rest @ ..] = args else {
        return Err("Dùng: lt-cli loop <bắt> <phát> [--mic]".into());
    };
    let mic = rest.iter().any(|a| a == "--mic");
    let capture_flow = if mic { Flow::Capture } else { Flow::Render };

    let source = CaptureSource::start(find(capture_flow, "bắt", capture_match)?, !mic)?;
    let sink = StreamPlayer::start(find(Flow::Render, "phát", output_match)?)?;
    println!("bắt {} → phát {} trong 10 giây", source.device_name(), sink.device_name());

    let started = Instant::now();
    let mut chunk = [0u8; 3200];
    let mut total = 0usize;
    while started.elapsed() < Duration::from_secs(10) {
        if let Some(f) = source.fault().or_else(|| sink.fault()) {
            return Err(format!("thiết bị âm thanh đã ngắt: {f}"));
        }
        let n = source.read(&mut chunk);
        if n == 0 {
            std::thread::sleep(Duration::from_millis(10));
            continue;
        }
        total += n;
        sink.write(&upsample_16k_to_24k(&chunk[..n]));
    }
    println!("đã chuyển {total} byte (kỳ vọng ~320000 với nguồn luôn chảy)");
    Ok(())
}

/// Kiểm không cần tai: phát tone 440 Hz (24 kHz, đúng định dạng API trả về) vào một thiết bị phát,
/// đồng thời bắt loopback CHÍNH thiết bị đó (ra 16 kHz, đúng định dạng gửi lên). Tần số đo lại
/// phải ~440 Hz: sai tần số mẫu ở bất kỳ nửa nào thì cao độ lệch theo tỉ lệ (vd 293 hoặc 660).
fn selftest(pattern: &str) -> Result<(), String> {
    let device = find(Flow::Render, "thiết bị", pattern)?;
    let sink = StreamPlayer::start(device.clone())?;
    let source = CaptureSource::start(device, true)?;
    println!("phát tone 440 Hz vào {} và bắt loopback lại trong 3 giây", sink.device_name());

    // 3 giây tone 440 Hz, biên độ 0,5, PCM i16 LE 24 kHz.
    let tone: Vec<u8> = (0..24_000 * 3)
        .flat_map(|i| {
            let v = (i as f32 * 440.0 * std::f32::consts::TAU / 24_000.0).sin() * 0.5 * i16::MAX as f32;
            (v as i16).to_le_bytes()
        })
        .collect();
    sink.write(&tone);

    let started = Instant::now();
    let mut captured = Vec::new();
    let mut chunk = [0u8; 3200];
    while started.elapsed() < Duration::from_millis(3500) {
        if let Some(f) = source.fault().or_else(|| sink.fault()) {
            return Err(format!("thiết bị âm thanh đã ngắt: {f}"));
        }
        let n = source.read(&mut chunk);
        captured.extend_from_slice(&chunk[..n]);
        std::thread::sleep(Duration::from_millis(10));
    }

    let samples: Vec<f32> = captured.chunks_exact(2).map(|b| i16::from_le_bytes([b[0], b[1]]) as f32 / 32768.0).collect();
    let first = samples.iter().position(|s| s.abs() >= 0.05).unwrap_or(0);
    let last = samples.iter().rposition(|s| s.abs() >= 0.05).unwrap_or(0);
    let loud: Vec<f32> = samples.get(first..=last).unwrap_or_default().to_vec();
    let peak = loud.iter().fold(0f32, |m, s| m.max(s.abs()));
    let crossings = loud.windows(2).filter(|w| w[0] < 0.0 && w[1] >= 0.0).count();
    let seconds = loud.len() as f32 / 16_000.0;
    let freq = if seconds > 0.0 { crossings as f32 / seconds } else { 0.0 };
    println!("bắt được {} byte, đoạn có tiếng {seconds:.2}s, đỉnh {peak:.3}, tần số ~{freq:.0} Hz", captured.len());
    // Đỉnh phải giữ ~0,5: thấp hơn nửa là mono chỉ ra một kênh (lỗi mask FRONT_LEFT đã gặp).
    if !(400.0..=480.0).contains(&freq) || !(0.45..=0.55).contains(&peak) {
        return Err("KHÔNG ĐẠT: kỳ vọng ~440 Hz, đỉnh 0,45–0,55".into());
    }
    println!("ĐẠT");
    Ok(())
}

/// Phát một file WAV PCM 16-bit mono 24 kHz ra thiết bị phát (để bơm giọng đọc thử vào cable).
fn play(args: &[String]) -> Result<(), String> {
    let [path, device, ..] = args else {
        return Err("Dùng: lt-cli play <file.wav> <thiết bị phát>".into());
    };
    let bytes = std::fs::read(path).map_err(|e| e.to_string())?;
    // Tìm khối "data" thay vì giả định header 44 byte.
    let pos = bytes.windows(4).position(|w| w == b"data").ok_or("không thấy khối data trong WAV")?;
    let pcm = &bytes[pos + 8..];
    let sink = StreamPlayer::start(find(Flow::Render, "thiết bị", device)?)?;
    sink.write(pcm);
    let secs = pcm.len() as f64 / 48_000.0;
    println!("phát {secs:.1}s vào {}", sink.device_name());
    std::thread::sleep(Duration::from_secs_f64(secs + 0.5));
    sink.fault().map_or(Ok(()), |f| Err(format!("thiết bị âm thanh đã ngắt: {f}")))
}

/// Chạy một chiều dịch như app thật, in sự kiện ra stdout, log vào ./logs. Enter để dừng.
/// `--rotate N` đè session.rotateAfterSeconds (để thử xoay phiên nhanh); `--seconds N` tự dừng.
fn translate(speak: bool, args: &[String]) -> Result<(), String> {
    use lt_core::run::{Direction, Event, TranslationRun};
    use lt_core::settings::{self, validate};

    let flag = |name: &str| -> Result<Option<u64>, String> {
        args.iter()
            .position(|a| a == name)
            .map(|i| args.get(i + 1).and_then(|v| v.parse().ok()).ok_or(format!("{name} cần một số")))
            .transpose()
    };
    let path = args
        .first()
        .filter(|a| !a.starts_with("--"))
        .map(std::path::PathBuf::from)
        .unwrap_or_else(|| std::env::current_exe().unwrap().with_file_name("settings.json"));

    let mut s = settings::load(&path)?;
    if let Some(r) = flag("--rotate")? {
        s.rotate_after_seconds = r as i32;
    }
    if let Some(e) = validate::validate_before_start(&s) {
        return Err(e);
    }
    let (dir, run_settings, ptt) = if speak {
        let sp = s.speak.clone().ok_or("settings.json chưa có mục speak")?;
        (Direction::Speak, sp.apply_to(&s), Some((sp.push_to_talk_key.vk, sp.push_to_talk_tail_ms)))
    } else {
        (Direction::Listen, s.clone(), None)
    };

    let (tx, mut rx) = tokio::sync::mpsc::unbounded_channel();
    let log_dir = std::env::current_dir().map_err(|e| e.to_string())?.join("logs");
    let run = TranslationRun::start(dir, &run_settings, ptt, &log_dir, tx)?;
    println!("đang chạy {dir:?}; log trong {}; Enter để dừng", log_dir.display());

    let enter = Arc::new(AtomicBool::new(false));
    {
        let enter = enter.clone();
        std::thread::spawn(move || {
            // EOF (stdin đóng khi chạy nền) không phải Enter: chỉ dừng khi đọc được một dòng.
            if std::io::stdin().read_line(&mut String::new()).is_ok_and(|n| n > 0) {
                enter.store(true, Ordering::SeqCst);
            }
        });
    }
    let started = Instant::now();
    let limit = flag("--seconds")?.map(Duration::from_secs);
    loop {
        while let Ok(ev) = rx.try_recv() {
            println!("[{:7.1}s] {ev:?}", started.elapsed().as_secs_f64());
            if let Event::Ended { reason, .. } = ev {
                return reason.map_or(Ok(()), |r| Err(format!("chiều dịch tự dừng: {r}")));
            }
        }
        if enter.load(Ordering::SeqCst) || limit.is_some_and(|l| started.elapsed() >= l) {
            break;
        }
        std::thread::sleep(Duration::from_millis(50));
    }
    run.stop();
    while let Ok(ev) = rx.try_recv() {
        println!("[{:7.1}s] {ev:?}", started.elapsed().as_secs_f64());
    }
    Ok(())
}

/// Nội suy tuyến tính 2→3 mẫu. Chỉ cho lệnh thử này; engine không cần (API trả 24 kHz sẵn).
fn upsample_16k_to_24k(pcm: &[u8]) -> Vec<u8> {
    let s: Vec<i16> = pcm.chunks_exact(2).map(|b| i16::from_le_bytes([b[0], b[1]])).collect();
    let mut out = Vec::with_capacity(s.len() * 3);
    for i in 0..s.len() * 3 / 2 {
        let pos = i as f32 * 2.0 / 3.0;
        let a = s[pos as usize] as f32;
        let b = *s.get(pos as usize + 1).unwrap_or(&s[pos as usize]) as f32;
        let v = a + (b - a) * pos.fract();
        out.extend_from_slice(&(v as i16).to_le_bytes());
    }
    out
}
