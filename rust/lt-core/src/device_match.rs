//! Khớp thiết bị theo TÊN chứ không theo chỉ số: chỉ số thay đổi mỗi khi cắm/rút USB.
//!
//! `to_lowercase` chứ không so ASCII: tên thiết bị trên máy tiếng Việt có thể có dấu.

/// Chỉ số thiết bị ĐẦU TIÊN có tên chứa `pattern` (không phân biệt hoa thường), hoặc None.
pub fn find_index(names: &[String], pattern: &str) -> Option<usize> {
    if pattern.trim().is_empty() {
        return None;
    }
    names.iter().position(|n| is_current(n, pattern))
}

/// Thiết bị này có phải cái `pattern` đang trỏ tới không. Pattern rỗng (chưa chọn) → false.
pub fn is_current(name: &str, pattern: &str) -> bool {
    !pattern.trim().is_empty() && name.to_lowercase().contains(&pattern.to_lowercase())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn names(v: &[&str]) -> Vec<String> {
        v.iter().map(|s| s.to_string()).collect()
    }

    #[test]
    fn khop_chuoi_con_khong_phan_biet_hoa_thuong() {
        assert_eq!(find_index(&names(&["Speakers", "CABLE Input (VB-Audio Virtual Cable)"]), "cable input"), Some(1));
    }

    #[test]
    fn khop_unicode_khac_hoa_thuong() {
        assert_eq!(find_index(&names(&["Speakers", "Tai nghe (Âm thanh USB)"]), "tai nghe (âm"), Some(1));
    }

    #[test]
    fn pattern_rong_khong_khop_gi() {
        assert_eq!(find_index(&names(&["Speakers"]), ""), None);
        assert_eq!(find_index(&names(&["Speakers"]), "   "), None);
    }

    #[test]
    fn lay_thiet_bi_dau_tien_khop() {
        assert_eq!(find_index(&names(&["Hi-Fi Cable Input", "CABLE Input"]), "Cable Input"), Some(0));
    }

    #[test]
    fn khong_khop_thi_none() {
        assert_eq!(find_index(&names(&["Speakers"]), "Headphones"), None);
    }

    #[test]
    fn is_current_rong_la_false() {
        assert!(!is_current("Headphones (AB13X)", ""));
        assert!(!is_current("Headphones (AB13X)", "  "));
    }

    #[test]
    fn is_current_theo_chuoi_con() {
        assert!(is_current("Headphones (AB13X USB Audio)", "headphones"));
        assert!(!is_current("Speakers", "headphones"));
    }
}
