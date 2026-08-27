using System.Globalization;
using System.Text;

namespace VirtualMicTts.Tts;

/// <summary>
/// Chọn giữa tiếng Việt và tiếng Anh bằng tỷ lệ chữ cái mang dấu riêng của tiếng Việt.
/// </summary>
/// <remarks>
/// Ngưỡng cố ý thấp và bất đối xứng, không phải luật đa số (spec §3.3). Vì hai chiều sai không
/// cân nhau: giọng Việt đọc từ tiếng Anh ra âm của người Việt nói tiếng Anh — bộ ASR nghe được;
/// còn giọng Anh đọc chữ Việt thì không có âm vị cho ô/ơ/ư/đ và thanh điệu, hỏng không cứu được.
/// Nên chỉ cần một lượng dấu đáng kể là đã đủ để chọn giọng Việt.
///
/// Giới hạn đã biết: tiếng Việt viết KHÔNG DẤU không có tín hiệu nào để nhận và sẽ ra "en".
/// Đã xác nhận với người dùng là không cần xử lý (spec §3.3).
/// </remarks>
public static class LanguageDetector
{
    /// <summary>Dấu tổ hợp Unicode — sau khi Normalize(FormD) thì dấu tiếng Việt nằm ở đây.</summary>
    private const char CombiningFirst = '\u0300';
    private const char CombiningLast = '\u036F';

    public static string Detect(string? text, double threshold)
    {
        if (string.IsNullOrEmpty(text)) return "en";

        var letters = 0;
        foreach (var c in text)
        {
            if (char.IsLetter(c)) letters++;
        }

        // Không có chữ cái nào (chuỗi rỗng, chỉ số, chỉ dấu câu) — không chia cho 0.
        if (letters == 0) return "en";

        var marked = 0;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            // đ/Đ là chữ riêng của bảng chữ cái tiếng Việt, KHÔNG phân rã thành d + dấu, nên
            // Normalize không sinh dấu tổ hợp cho nó. Phải đếm tay, nếu không "đang chay" sẽ
            // bị nhận là tiếng Anh.
            if (c is 'đ' or 'Đ') marked++;
            else if (c >= CombiningFirst && c <= CombiningLast) marked++;
        }

        return (double)marked / letters >= threshold ? "vi" : "en";
    }
}
