//! Ghép mảnh transcript thành dòng để hiển thị.
//!
//! Server gửi MẢNH (vài từ), mảnh gốc và mảnh dịch xen kẽ, không khớp cặp — nên không ghép cặp
//! gốc–dịch. Mỗi dòng là một loạt mảnh CÙNG loại của cùng một chiều; mảnh loại khác tới thì sang
//! dòng mới. Việc ghép chỉ nằm ở UI; file log vẫn ghi từng mảnh.

pub use std::collections::VecDeque;

use lt_core::run::{Direction, TranscriptKind};

/// Giữ trong bộ nhớ chừng này dòng gần nhất; file log vẫn ghi đủ.
pub const MAX_LINES: usize = 500;

#[derive(Debug, Clone)]
pub struct Line {
    pub dir: Direction,
    pub kind: TranscriptKind,
    pub text: String,
}

pub fn push(lines: &mut VecDeque<Line>, dir: Direction, kind: TranscriptKind, fragment: &str) {
    if fragment.trim().is_empty() {
        return;
    }
    match lines.back_mut() {
        Some(last) if last.dir == dir && last.kind == kind => last.text.push_str(fragment),
        _ => {
            lines.push_back(Line { dir, kind, text: fragment.trim_start().to_owned() });
            if lines.len() > MAX_LINES {
                lines.pop_front();
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use lt_core::run::{Direction, TranscriptKind};

    fn src(lang: &str) -> TranscriptKind {
        TranscriptKind::Source { language: Some(lang.into()) }
    }

    fn texts(lines: &VecDeque<Line>) -> Vec<&str> {
        lines.iter().map(|l| l.text.as_str()).collect()
    }

    #[test]
    fn manh_cung_loai_cung_chieu_noi_vao_dong_cuoi() {
        let mut l = VecDeque::new();
        push(&mut l, Direction::Listen, src("en"), "Today we");
        push(&mut l, Direction::Listen, src("en"), " will");
        assert_eq!(texts(&l), vec!["Today we will"]);
    }

    #[test]
    fn doi_loai_thi_sang_dong_moi() {
        let mut l = VecDeque::new();
        push(&mut l, Direction::Listen, src("en"), "Thank you");
        push(&mut l, Direction::Listen, TranscriptKind::Translation, " Cảm ơn");
        assert_eq!(texts(&l), vec!["Thank you", "Cảm ơn"]);
    }

    #[test]
    fn doi_chieu_thi_sang_dong_moi() {
        let mut l = VecDeque::new();
        push(&mut l, Direction::Listen, src("en"), "a");
        push(&mut l, Direction::Speak, src("en"), "b");
        assert_eq!(l.len(), 2);
    }

    #[test]
    fn manh_rong_hoac_trang_bi_bo_qua() {
        let mut l = VecDeque::new();
        push(&mut l, Direction::Listen, src("en"), "");
        push(&mut l, Direction::Listen, src("en"), "   ");
        assert!(l.is_empty());
        push(&mut l, Direction::Listen, src("en"), "x");
        push(&mut l, Direction::Listen, TranscriptKind::Translation, "  ");
        assert_eq!(texts(&l), vec!["x"]);
    }

    #[test]
    fn gioi_han_500_dong() {
        let mut l = VecDeque::new();
        for i in 0..=MAX_LINES {
            let kind = if i % 2 == 0 { src("en") } else { TranscriptKind::Translation };
            push(&mut l, Direction::Listen, kind, &format!("l{i}"));
        }
        assert_eq!(l.len(), MAX_LINES);
        assert_eq!(l[0].text, "l1");
    }

    #[test]
    fn doi_ngon_ngu_nguon_thi_sang_dong_moi() {
        let mut l = VecDeque::new();
        push(&mut l, Direction::Listen, src("en"), "hello");
        push(&mut l, Direction::Listen, src("vi"), "xin chào");
        assert_eq!(l.len(), 2);
    }
}
