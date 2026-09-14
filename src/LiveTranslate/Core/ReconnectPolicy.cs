namespace LiveTranslate.Core;

/// <summary>Có nên mở lại phiên sau khi một phiên kết thúc ngoài ý muốn hay không.</summary>
public sealed class ReconnectPolicy
{
    /// <summary>
    /// Cuộc họp một tiếng có thể rớt mạng vài lần rải rác, nên chỉ đếm hỏng LIÊN TIẾP.
    /// </summary>
    public const int MaxConsecutiveFailures = 5;

    private int _failures;

    public int ConsecutiveFailures => _failures;

    /// <summary>
    /// Hết quota là lỗi không cứu được bằng cách thử lại.
    /// </summary>
    /// <remarks>
    /// Đo được trên spike: gửi vượt tốc real-time dẫn tới <c>1011 Resource has been exhausted</c>.
    /// Nối lại vòng lặp ở trạng thái đó chỉ đốt nốt phần quota còn lại, và người dùng mất cả
    /// buổi họp mà không hiểu tại sao. Thà dừng hẳn và nói thẳng.
    /// </remarks>
    public static bool IsFatal(string closeReason) =>
        closeReason.Contains("1011", StringComparison.Ordinal)
        || closeReason.Contains("exhausted", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gọi sau mỗi lần mở phiên thành công.</summary>
    public void Reset() => _failures = 0;

    public bool ShouldRetry(string closeReason)
    {
        if (IsFatal(closeReason)) return false;
        return ++_failures < MaxConsecutiveFailures;
    }
}
