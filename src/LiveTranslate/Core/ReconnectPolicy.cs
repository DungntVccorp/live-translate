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

    /// <summary>
    /// Gọi khi server đã CHẤP NHẬN cấu hình (<c>setupComplete</c>), không phải khi vừa bắt tay xong.
    /// </summary>
    /// <remarks>
    /// Bắt tay WebSocket thành công mới chỉ chứng minh mạng thông. Xoá bộ đếm ngay lúc đó thì
    /// một lỗi giao thức dai dẳng — như <c>1007 InvalidPayloadData</c> đã gặp thật ở spike khi
    /// đặt sai chỗ hai trường transcription — sẽ mở được phiên rồi đóng ngay mỗi vòng, bộ đếm
    /// về 0 mỗi vòng, và app nối lại vô hạn mà không bao giờ báo cho người dùng biết là hỏng.
    /// </remarks>
    public void Reset() => _failures = 0;

    public bool ShouldRetry(string closeReason)
    {
        if (IsFatal(closeReason)) return false;
        return ++_failures < MaxConsecutiveFailures;
    }
}
