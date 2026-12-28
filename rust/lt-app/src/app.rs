//! Màn chính: hai tab Nghe/Nói, transcript gập/mở, kiểm tra thiết bị, mở log.
//!
//! `settings.json` là nguồn sự thật duy nhất: đọc lại khi khởi động, khi mở Cài đặt và MỖI lần
//! bấm Bật. Chiều đang chạy giữ bản cấu hình nó nhận lúc bật.

use std::path::PathBuf;
use std::time::Duration;

use iced::futures::SinkExt;
use iced::widget::{button, checkbox, column, container, pick_list, responsive, row, scrollable, text, text_input, Space};
use iced::{window, Color, Element, Length, Subscription, Task, Theme};
use tokio::sync::mpsc::UnboundedSender;

use lt_core::audio::{self, probe, Flow};
use lt_core::device_match;
use lt_core::run::{Direction, Event, TranscriptKind, TranslationRun};
use lt_core::settings::{self, validate, writer, AppSettings};

use crate::settings_screen::{self, Form, Kind, FIELDS};
use crate::transcript::{self, Line, VecDeque};

const TITLE: &str = "LiveTranslate";
const PROBE_SECONDS: u64 = 8;
const MUTED_HINT: &str = "Bạn đang bị câm trong cuộc họp — đổi mic của app họp về mic thật.";
/// Transcript luôn cao ít nhất chừng này; cửa sổ cao hơn thì phần dư dồn hết cho transcript.
const TRANSCRIPT_MIN: f32 = 220.0;
/// Chiều cao mọi thứ khác trên màn chính khi transcript đang mở (đo từ layout thật).
const PAGE_OVERHEAD: f32 = 372.0;
/// Cửa sổ không được kéo nhỏ hơn mức này: dưới đó tiêu đề thẻ đè lên nút Bật và ô chọn thiết bị xuống dòng.
const MIN_WIDTH: f32 = 520.0;
const MIN_HEIGHT: f32 = 420.0;

pub fn run(settings_path: PathBuf, log_dir: PathBuf) -> iced::Result {
    iced::application(move || App::new(settings_path.clone(), log_dir.clone()), App::update, App::view)
        // Kích thước, mức tối thiểu và cách thoát đặt chung một chỗ.
        .window(iced::window::Settings {
            size: iced::Size::new(880.0, 480.0),
            min_size: Some(iced::Size::new(MIN_WIDTH, MIN_HEIGHT)),
            exit_on_close_request: false,
            ..Default::default()
        })
        .title(TITLE)
        .theme(|_: &App| Theme::Dark)
        .subscription(App::subscription)
        .run()
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Slot {
    Capture,
    Output,
}

#[derive(Debug, Clone)]
pub enum Message {
    EventsReady(UnboundedSender<Event>),
    Engine(Event),
    Toggle(Direction),
    SelectTab(Direction),
    DismissError(Direction),
    RefreshDevices(Direction, Slot),
    PickDevice(Direction, Slot, String),
    ToggleTranscript,
    CheckDevices,
    ProbeDone(String),
    OpenLogs,
    OpenSettingsFile,
    CloseRequested,
    OpenSettings,
    SettingsEdit(&'static str, String),
    SettingsShowKey,
    SettingsSave,
    SettingsCancel,
}

#[derive(Default)]
struct Card {
    run: Option<TranslationRun>,
    status: String,
    error: Option<String>,
    capture_names: Vec<String>,
    output_names: Vec<String>,
}

/// Màn ⚙ Cài đặt đang mở.
struct SettingsState {
    /// Giá trị lúc mở màn: Lưu chỉ vá những trường khác với bản này.
    before: Form,
    form: Form,
    has_speak: bool,
    show_key: bool,
    error: Option<String>,
}

enum Probe {
    Idle,
    Running,
    Done(String),
}

pub struct App {
    settings_path: PathBuf,
    log_dir: PathBuf,
    config: Result<AppSettings, String>,
    events: Option<UnboundedSender<Event>>,
    listen: Card,
    speak: Card,
    tab: Direction,
    transcript: VecDeque<Line>,
    transcript_open: bool,
    probe: Probe,
    settings: Option<SettingsState>,
}

impl App {
    fn new(settings_path: PathBuf, log_dir: PathBuf) -> Self {
        let config = settings::load(&settings_path);
        let mut app = Self {
            settings_path,
            log_dir,
            config,
            events: None,
            listen: Card { status: "Đã tắt".into(), ..Card::default() },
            speak: Card::default(),
            tab: Direction::Listen,
            transcript: VecDeque::new(),
            transcript_open: false,
            probe: Probe::Idle,
            settings: None,
        };
        app.speak.status = app.speak_idle_status();
        for dir in [Direction::Listen, Direction::Speak] {
            for slot in [Slot::Capture, Slot::Output] {
                app.refresh(dir, slot);
            }
        }
        app
    }

    fn card(&mut self, dir: Direction) -> &mut Card {
        match dir {
            Direction::Listen => &mut self.listen,
            Direction::Speak => &mut self.speak,
        }
    }

    fn speak_idle_status(&self) -> String {
        match &self.config {
            Ok(s) if s.speak.is_none() => "chưa cấu hình".into(),
            _ => "Đã tắt".into(),
        }
    }

    // --- update ---

    fn update(&mut self, message: Message) -> Task<Message> {
        match message {
            Message::EventsReady(tx) => self.events = Some(tx),
            Message::Engine(event) => return self.on_engine(event),
            Message::Toggle(dir) => self.toggle(dir),
            Message::SelectTab(dir) => self.tab = dir,
            Message::DismissError(dir) => self.card(dir).error = None,
            Message::RefreshDevices(dir, slot) => self.refresh(dir, slot),
            Message::PickDevice(dir, slot, name) => self.pick_device(dir, slot, &name),
            Message::ToggleTranscript => self.transcript_open = !self.transcript_open,
            Message::CheckDevices => return self.check_devices(),
            Message::ProbeDone(text) => self.probe = Probe::Done(text),
            Message::OpenLogs => {
                let _ = std::fs::create_dir_all(&self.log_dir);
                let _ = std::process::Command::new("explorer").arg(&self.log_dir).spawn();
            }
            Message::OpenSettingsFile => {
                let _ = std::process::Command::new("explorer").arg(&self.settings_path).spawn();
            }
            Message::OpenSettings => self.open_settings(),
            Message::SettingsEdit(path, value) => {
                if let Some(st) = &mut self.settings {
                    if let Some(field) = st.form.fields.iter_mut().find(|(p, _)| *p == path) {
                        field.1 = value;
                    }
                }
            }
            Message::SettingsShowKey => {
                if let Some(st) = &mut self.settings {
                    st.show_key = !st.show_key;
                }
            }
            Message::SettingsSave => self.save_settings(),
            Message::SettingsCancel => self.settings = None,
            Message::CloseRequested => {
                // Mỗi chiều tự dừng và tự dọn (chờ tối đa 5 giây) trước khi thoát.
                self.listen.run.take();
                self.speak.run.take();
                return iced::exit();
            }
        }
        Task::none()
    }

    fn on_engine(&mut self, event: Event) -> Task<Message> {
        match event {
            Event::Status { dir, text } => self.card(dir).status = text,
            Event::Transcript { dir, kind, text } => transcript::push(&mut self.transcript, dir, kind, &text),
            Event::Ended { dir, reason } => {
                self.card(dir).run.take();
                let Some(reason) = reason else { return Task::none() };
                // Người dùng đang NGHE chứ không nhìn màn hình: lỗi phải nổi lên trước mặt.
                self.card(dir).error = Some(match dir {
                    Direction::Listen => format!("Dịch nghe đã dừng.\n\n{reason}"),
                    Direction::Speak => format!("Dịch nói đã dừng.\n\n{reason}\n\n{MUTED_HINT}"),
                });
                return window::latest().and_then(|id| {
                    Task::batch([
                        window::minimize(id, false),
                        window::gain_focus(id),
                        window::request_user_attention(id, Some(window::UserAttention::Critical)),
                    ])
                });
            }
        }
        Task::none()
    }

    fn toggle(&mut self, dir: Direction) {
        if let Some(run) = self.card(dir).run.take() {
            run.stop();
            return;
        }
        let error = self.start(dir).err();
        let card = self.card(dir);
        card.error = error.map(|e| match dir {
            // Mic của app họp có thể đã trỏ sẵn Hi-Fi Cable Output: không bật được = vẫn đang câm.
            Direction::Speak => {
                format!("{e}\n\nNếu app họp đang dùng mic Hi-Fi Cable Output, bạn đang bị câm — đổi về mic thật.")
            }
            Direction::Listen => e,
        });
    }

    fn start(&mut self, dir: Direction) -> Result<(), String> {
        // Đọc lại file MỖI lần bật: sửa tay settings.json rồi bấm Bật là ăn ngay.
        self.config = settings::load(&self.settings_path);
        let s = self.config.clone()?;
        if let Some(e) = validate::validate_before_start(&s) {
            return Err(e);
        }
        let (run_settings, ptt) = match dir {
            Direction::Listen => (s.clone(), None),
            Direction::Speak => {
                let sp = s.speak.as_ref().ok_or("Chưa có mục speak: chọn mic ở tab Nói trước.")?;
                (sp.apply_to(&s), Some((sp.push_to_talk_key.vk, sp.push_to_talk_tail_ms)))
            }
        };
        let events = self.events.clone().ok_or("Cửa sổ chưa sẵn sàng, thử lại sau một giây.")?;
        let run = TranslationRun::start(dir, &run_settings, ptt, &self.log_dir, events)?;
        let card = self.card(dir);
        card.run = Some(run);
        card.error = None;
        Ok(())
    }

    fn refresh(&mut self, dir: Direction, slot: Slot) {
        let names = audio::list_names(flow_of(dir, slot)).unwrap_or_default();
        let card = self.card(dir);
        match slot {
            Slot::Capture => card.capture_names = names,
            Slot::Output => card.output_names = names,
        }
    }

    fn pick_device(&mut self, dir: Direction, slot: Slot, name: &str) {
        // Chỉ chặn khi CHÍNH chiều này đang chạy; đổi mic chiều nói lúc chiều nghe đang dịch là hợp lệ.
        if self.card(dir).run.is_some() {
            return;
        }
        let section = format!("{}{}", dir.key_prefix(), if slot == Slot::Capture { "capture" } else { "output" });
        let result = std::fs::read_to_string(&self.settings_path)
            .map_err(|e| e.to_string())
            .and_then(|json| writer::patch_device_match(&json, &section, name))
            // Nạp thử TRƯỚC khi ghi: nạp là nơi luật chạy. Ghi trước rồi mới biết bị từ chối thì
            // file trên đĩa và cấu hình trong bộ nhớ lệch nhau.
            .and_then(|patched| settings::from_json(&patched).map(|loaded| (patched, loaded)));
        match result {
            Err(e) => self.card(dir).error = Some(format!("Không đổi được thiết bị, giữ nguyên cấu hình cũ.\n\n{e}")),
            Ok((patched, loaded)) => match std::fs::write(&self.settings_path, patched) {
                Err(e) => self.card(dir).error = Some(format!("Không ghi được settings.json.\n\n{e}")),
                Ok(()) => {
                    self.config = Ok(loaded);
                    self.card(dir).error = None;
                    if self.speak.run.is_none() {
                        self.speak.status = self.speak_idle_status();
                    }
                }
            },
        }
    }

    fn open_settings(&mut self) {
        // Đọc lại file khi mở màn, để bắt kịp những gì người dùng sửa tay.
        let read = std::fs::read_to_string(&self.settings_path).map_err(|e| format!("Không đọc được settings.json: {e}"));
        let opened = read.and_then(|text| {
            let tree = settings::parse_tree(&text)?;
            self.config = settings::from_json(&text);
            self.config.as_ref().map_err(Clone::clone)?;
            Ok(tree)
        });
        match opened {
            Err(e) => self.config = Err(e),
            Ok(tree) => {
                let form = settings_screen::form_from_tree(&tree);
                let has_speak = settings_screen::lookup(&tree, "speak").is_some_and(serde_json::Value::is_object);
                self.settings = Some(SettingsState { before: form.clone(), form, has_speak, show_key: false, error: None });
            }
        }
    }

    fn save_settings(&mut self) {
        let busy = self.listen.run.is_some() || self.speak.run.is_some();
        let Some(st) = &mut self.settings else { return };
        if busy {
            st.error = Some("Đang dịch dở. Tắt cả hai chiều rồi mới lưu cài đặt.".into());
            return;
        }
        let result = settings_screen::changed(&st.before, &st.form).and_then(|edits| {
            if edits.is_empty() {
                return Ok(None);
            }
            let edits: Vec<(&str, serde_json::Value)> = edits.iter().map(|(p, v)| (p.as_str(), v.clone())).collect();
            let json = std::fs::read_to_string(&self.settings_path).map_err(|e| e.to_string())?;
            let patched = writer::patch(&json, &edits)?;
            // Nạp thử TRƯỚC khi ghi: lỗi luật hiện ngay dưới nút Lưu, file không bị đụng.
            let loaded = settings::from_json(&patched)?;
            std::fs::write(&self.settings_path, patched).map_err(|e| format!("Không ghi được settings.json.\n\n{e}"))?;
            Ok(Some(loaded))
        });
        match result {
            Err(e) => st.error = Some(e),
            Ok(loaded) => {
                if let Some(loaded) = loaded {
                    self.config = Ok(loaded);
                }
                self.settings = None;
                if self.speak.run.is_none() {
                    self.speak.status = self.speak_idle_status();
                }
            }
        }
    }

    fn check_devices(&mut self) -> Task<Message> {
        let Ok(s) = &self.config else { return Task::none() };
        let pattern = s.capture_device_match.clone();
        self.probe = Probe::Running;
        Task::perform(
            async move {
                tokio::task::spawn_blocking(move || match audio::find(Flow::Render, &pattern) {
                    Err(audio::FindError::NotFound { available }) => {
                        audio::not_found_message("capture.deviceMatch", &pattern, &available)
                    }
                    Err(audio::FindError::Os(e)) => e,
                    Ok(device) => match probe::measure(device, Duration::from_secs(PROBE_SECONDS)) {
                        Err(e) => format!("Đo thất bại: {e}"),
                        Ok(r) => format!(
                            "{}\nByte bằng 0 nghĩa là không có dữ liệu nào vào — sai thiết bị, hoặc thiết bị \
                             không bơm im lặng khi rảnh (Hi-Fi Cable): phát thử âm thanh trong lúc đo.\n\
                             Byte lớn mà biên độ 0,0000 nghĩa là có dòng chảy nhưng đang im lặng.",
                            r.report(PROBE_SECONDS)
                        ),
                    },
                })
                .await
                .unwrap_or_else(|e| format!("Đo thất bại: {e}"))
            },
            Message::ProbeDone,
        )
    }

    // --- subscription ---

    fn subscription(&self) -> Subscription<Message> {
        Subscription::batch([Subscription::run(engine_events), window::close_requests().map(|_| Message::CloseRequested)])
    }

    // --- view ---

    fn view(&self) -> Element<'_, Message> {
        if let Some(st) = &self.settings {
            // Lỗi làm dừng dịch phải thấy NGAY cả khi đang ở màn Cài đặt (cửa sổ đã tự nổi lên).
            let errors: Vec<&String> = [&self.listen.error, &self.speak.error].into_iter().flatten().collect();
            return settings_view(st, errors);
        }
        // Chiều cao cửa sổ quyết định chiều cao transcript: kéo cửa sổ cao lên thì transcript dài ra.
        responsive(|size| scrollable(self.page(size.height)).into()).into()
    }

    fn page(&self, window_height: f32) -> Element<'_, Message> {
        let mut page = column![].spacing(12).padding(14);

        let gear = button(text("⚙ Cài đặt")).style(button::text);
        // File lỗi thì không vá được: khoá Cài đặt, chỉ chừa nút "Mở settings.json".
        let gear = if self.config.is_ok() { gear.on_press(Message::OpenSettings) } else { gear };
        page = page.push(row![Space::new().width(Length::Fill), gear]);

        if let Err(e) = &self.config {
            page = page.push(
                container(
                    row![
                        text(format!("Lỗi cấu hình: {e}")).width(Length::Fill),
                        button(text("Mở settings.json")).on_press(Message::OpenSettingsFile),
                    ]
                    .spacing(10),
                )
                .padding(10)
                .width(Length::Fill)
                .style(container::danger),
            );
        }

        page = page.push(row![self.tab_view(Direction::Listen), self.tab_view(Direction::Speak)].spacing(6));
        page = page.push(self.card_view(self.tab));

        let arrow = if self.transcript_open { "▾" } else { "▸" };
        page = page.push(button(text(format!("{arrow} Transcript"))).style(button::text).on_press(Message::ToggleTranscript));
        if self.transcript_open {
            page = page.push(self.transcript_view((window_height - PAGE_OVERHEAD).max(TRANSCRIPT_MIN)));
        }

        let check = button(text("Kiểm tra thiết bị")).style(button::secondary);
        let check = if self.listen.run.is_none() && self.config.is_ok() && !matches!(self.probe, Probe::Running) {
            check.on_press(Message::CheckDevices)
        } else {
            check
        };
        page = page.push(row![check, button(text("Mở thư mục log")).style(button::secondary).on_press(Message::OpenLogs)].spacing(10));

        match &self.probe {
            Probe::Idle => {}
            Probe::Running => page = page.push(text(format!("Đang đo {PROBE_SECONDS} giây…"))),
            Probe::Done(r) => page = page.push(container(text(r).font(iced::Font::MONOSPACE)).padding(8).style(container::bordered_box)),
        }

        page.into()
    }

    /// Màu chấm trạng thái: đang chạy / lỗi / rảnh.
    fn dot(card: &Card) -> Color {
        if card.run.is_some() {
            Color::from_rgb8(0x22, 0xc5, 0x5e)
        } else if card.error.is_some() {
            Color::from_rgb8(0xef, 0x44, 0x44)
        } else {
            Color::from_rgb8(0x9a, 0xa0, 0xaa)
        }
    }

    fn tab_view(&self, dir: Direction) -> Element<'_, Message> {
        let (label, card) = match dir {
            Direction::Listen => ("🎧 Dịch nghe", &self.listen),
            Direction::Speak => ("🎤 Dịch nói", &self.speak),
        };
        let active = self.tab == dir;
        // Chấm trạng thái nằm trên tab: chiều đang ẩn bị lỗi thì vẫn thấy.
        button(row![text("●").color(Self::dot(card)), text(label)].spacing(6))
            .style(if active { button::secondary } else { button::text })
            .on_press(Message::SelectTab(dir))
            .into()
    }

    fn card_view(&self, dir: Direction) -> Element<'_, Message> {
        let card = match dir {
            Direction::Listen => &self.listen,
            Direction::Speak => &self.speak,
        };
        let config = self.config.as_ref().ok();
        let speak = config.and_then(|c| c.speak.as_ref());
        // Chưa có mục speak: vẫn hiện mặc định (ja, Hi-Fi Cable Input) để người dùng biết chọn gì.
        let speak_shown = speak.cloned().unwrap_or_default();
        let running = card.run.is_some();

        let (title, lang) = match dir {
            Direction::Listen => ("🎧 Dịch nghe", config.map(|c| c.target_language_code.clone())),
            Direction::Speak => ("🎤 Dịch nói", config.map(|_| speak_shown.target_language_code.clone())),
        };
        let title = text(format!("{title} → {}", lang.unwrap_or_else(|| "?".into()))).size(16);

        let toggle_label = match (running, dir, speak) {
            (true, _, _) => "Tắt".to_owned(),
            (false, Direction::Speak, Some(sp)) => format!("Bật (giữ {})", sp.push_to_talk_key.name),
            (false, _, _) => "Bật".to_owned(),
        };
        let can_toggle = running || (config.is_some() && (dir == Direction::Listen || speak.is_some()));
        let toggle = button(text(toggle_label)).style(if running { button::danger } else { button::primary });
        let toggle = if can_toggle { toggle.on_press(Message::Toggle(dir)) } else { toggle };

        let dot = Self::dot(card);

        let (capture_label, output_label) = match dir {
            Direction::Listen => ("Bắt từ", "Phát ra"),
            Direction::Speak => ("Mic", "Phát vào"),
        };
        let (capture_pattern, output_pattern) = match dir {
            Direction::Listen => (config.map(|c| c.capture_device_match.as_str()), config.map(|c| c.output_device_match.as_str())),
            Direction::Speak => (
                config.map(|_| speak_shown.capture_device_match.as_str()),
                config.map(|_| speak_shown.output_device_match.as_str()),
            ),
        };

        let mut body = column![
            row![title, Space::new().width(Length::Fill), toggle].align_y(iced::Alignment::Center),
            row![text("●").color(dot), text(&card.status)].spacing(6),
            self.device_row(dir, Slot::Capture, capture_label, &card.capture_names, capture_pattern.unwrap_or(""), running),
            self.device_row(dir, Slot::Output, output_label, &card.output_names, output_pattern.unwrap_or(""), running),
        ]
        .spacing(8);

        if let Some(error) = &card.error {
            body = body.push(
                container(
                    row![
                        text(error).width(Length::Fill),
                        button(text("✕")).style(button::text).on_press(Message::DismissError(dir)),
                    ]
                    .spacing(6),
                )
                .padding(8)
                .width(Length::Fill)
                .style(container::danger),
            );
        }

        container(body).padding(12).width(Length::Fill).style(container::bordered_box).into()
    }

    fn device_row<'a>(
        &self,
        dir: Direction,
        slot: Slot,
        label: &'a str,
        names: &'a [String],
        pattern: &str,
        running: bool,
    ) -> Element<'a, Message> {
        let label = text(label).width(70).color(Color::from_rgb8(0x9a, 0xa0, 0xaa));
        // So bằng chuỗi con chứ không bằng nhau: deviceMatch là CHUỖI CON.
        let selected = names.iter().find(|n| device_match::is_current(n, pattern)).cloned();
        let locked = running || self.config.is_err();
        let picker: Element<'a, Message> = if locked {
            text(selected.unwrap_or_else(|| pattern.to_owned())).width(Length::Fill).into()
        } else {
            pick_list(names, selected, move |name| Message::PickDevice(dir, slot, name))
                .placeholder(if pattern.is_empty() { "(chưa chọn)" } else { "(không thấy thiết bị khớp)" })
                .on_open(Message::RefreshDevices(dir, slot))
                .width(Length::Fill)
                .into()
        };
        row![label, picker].spacing(8).align_y(iced::Alignment::Center).into()
    }

    fn transcript_view(&self, height: f32) -> Element<'_, Message> {
        let lines = self.transcript.iter().map(|line| {
            let (prefix, color) = match &line.kind {
                TranscriptKind::Source { language } => (
                    format!("[{}{}] ", if line.dir == Direction::Speak { "nói " } else { "" }, language.as_deref().unwrap_or("?")),
                    Color::from_rgb8(0x9a, 0xa0, 0xaa),
                ),
                TranscriptKind::Translation => ("→ ".to_owned(), Color::from_rgb8(0xf0, 0xf0, 0xf0)),
            };
            text(format!("{prefix}{}", line.text)).color(color).into()
        });
        container(scrollable(column(lines).spacing(4).padding(8)).anchor_bottom().height(height))
            .style(container::bordered_box)
            .width(Length::Fill)
            .into()
    }
}

fn settings_view<'a>(st: &'a SettingsState, errors: Vec<&'a String>) -> Element<'a, Message> {
    let mut page = column![].spacing(10).padding(14);
    for e in errors {
        page = page.push(container(text(e)).padding(8).width(Length::Fill).style(container::danger));
    }
    page = page.push(text("Cài đặt").size(20));
    if !st.has_speak {
        page = page.push(text("Chọn mic ở tab Nói để bật phần chiều nói.").color(Color::from_rgb8(0x9a, 0xa0, 0xaa)));
    }
    for (&(path, label, kind), (_, value)) in FIELDS.iter().zip(&st.form.fields) {
        let enabled = st.has_speak || !path.starts_with("speak.");
        let input: Element<'_, Message> = match kind {
            Kind::Bool => checkbox(value == "true")
                .on_toggle_maybe(enabled.then_some(move |b: bool| Message::SettingsEdit(path, b.to_string())))
                .into(),
            _ => {
                let field = text_input("", value)
                    .on_input_maybe(enabled.then_some(move |v| Message::SettingsEdit(path, v)))
                    .secure(path == "apiKey" && !st.show_key)
                    .width(Length::Fill);
                if path == "apiKey" {
                    let label = if st.show_key { "Ẩn" } else { "Hiện" };
                    row![field, button(text(label)).style(button::secondary).on_press(Message::SettingsShowKey)].spacing(6).into()
                } else {
                    field.into()
                }
            }
        };
        page = page.push(row![text(label).width(300), input].spacing(10).align_y(iced::Alignment::Center));
    }
    page = page.push(
        row![
            button(text("Lưu")).style(button::primary).on_press(Message::SettingsSave),
            button(text("Huỷ")).style(button::secondary).on_press(Message::SettingsCancel),
        ]
        .spacing(10),
    );
    if let Some(e) = &st.error {
        page = page.push(container(text(e)).padding(8).width(Length::Fill).style(container::danger));
    }
    scrollable(page).into()
}

fn flow_of(dir: Direction, slot: Slot) -> Flow {
    // "Bắt từ" của chiều nghe liệt kê thiết bị PHÁT: chiều nghe bắt loopback.
    match (dir, slot) {
        (Direction::Speak, Slot::Capture) => Flow::Capture,
        _ => Flow::Render,
    }
}

/// Cầu nối engine → iced: tạo channel, đưa đầu gửi cho App, rồi chuyển mọi sự kiện thành Message.
fn engine_events() -> impl iced::futures::Stream<Item = Message> {
    iced::stream::channel(100, async |mut output: iced::futures::channel::mpsc::Sender<Message>| {
        let (tx, mut rx) = tokio::sync::mpsc::unbounded_channel();
        let _ = output.send(Message::EventsReady(tx)).await;
        while let Some(event) = rx.recv().await {
            let _ = output.send(Message::Engine(event)).await;
        }
    })
}
