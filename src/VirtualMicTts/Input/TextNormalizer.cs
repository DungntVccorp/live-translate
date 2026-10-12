using System.Text;

namespace VirtualMicTts.Input;

public sealed record NormalizedText(string Text, bool WasTruncated);

public static class TextNormalizer
{
    private static readonly char[] SentenceEnders = { '.', '!', '?', '\n' };

    /// <summary>
    /// Chuẩn hóa text thô từ clipboard. Trả về null nếu không có gì đáng đọc —
    /// người gọi phải coi null là "bỏ qua, không gửi phím tắt" (BB-3).
    /// </summary>
    public static NormalizedText? Normalize(string? raw, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var unified = raw.Replace("\r\n", "\n").Replace('\r', '\n');

        var cleaned = new StringBuilder(unified.Length);
        foreach (var ch in unified)
        {
            if (ch == '\n') { cleaned.Append('\n'); continue; }
            if (ch == '\t' || ch == ' ') { cleaned.Append(' '); continue; }
            if (char.IsControl(ch)) continue;
            cleaned.Append(ch);
        }

        var lines = cleaned.ToString()
            .Split('\n')
            .Select(line => CollapseSpaces(line).Trim());

        var text = string.Join("\n", lines).Trim();

        while (text.Contains("\n\n\n"))
            text = text.Replace("\n\n\n", "\n\n");

        if (text.Length == 0) return null;

        // maxChars <= 0 nghĩa là không còn ngân sách ký tự nào để nói. Phải trả về null
        // (chứ không phải NormalizedText rỗng) vì null là tín hiệu duy nhất báo cho người
        // gọi "bỏ qua, không gửi phím tắt" — nếu trả về text rỗng, người gọi vẫn tưởng có
        // nội dung và sẽ bật mic ảo lên để phát... im lặng.
        if (maxChars <= 0) return null;

        if (text.Length <= maxChars) return new NormalizedText(text, false);

        return new NormalizedText(Truncate(text, maxChars), true);
    }

    private static string CollapseSpaces(string line)
    {
        var sb = new StringBuilder(line.Length);
        var previousWasSpace = false;
        foreach (var ch in line)
        {
            if (ch == ' ')
            {
                if (!previousWasSpace) sb.Append(' ');
                previousWasSpace = true;
            }
            else
            {
                sb.Append(ch);
                previousWasSpace = false;
            }
        }
        return sb.ToString();
    }

    private static string Truncate(string text, int maxChars)
    {
        var window = text.AsSpan(0, maxChars);

        var sentenceCut = window.LastIndexOfAny(SentenceEnders);
        if (sentenceCut >= 0)
            return text[..(sentenceCut + 1)].TrimEnd();

        var wordCut = window.LastIndexOf(' ');
        if (wordCut > 0)
            return text[..wordCut].TrimEnd();

        return text[..maxChars];
    }
}
