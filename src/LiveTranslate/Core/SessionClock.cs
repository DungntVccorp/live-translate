namespace LiveTranslate.Core;

/// <summary>
/// Quyết định khi nào xoay sang phiên WebSocket mới.
/// </summary>
/// <remarks>
/// Đo được trên hai phiên liên tiếp: server gửi <c>goAway</c> ở 540,7s và 540,6s — tức 9:00,6
/// vào mỗi phiên — rồi abort đúng 50,0s sau lần <c>goAway</c> gần nhất. Và cả hai phiên đều
/// chết bằng <c>1008 PolicyViolation — client failed to close the connection after receiving
/// a GoAway signal</c>: đóng sau <c>goAway</c> là NGHĨA VỤ của client.
///
/// Nên ta xoay chủ động ở 510s, chừa 30s biên, và không bao giờ để server phải cảnh báo.
/// <see cref="GoAwayReceived"/> chỉ là lưới an toàn phòng khi Google đổi mốc.
/// </remarks>
public sealed class SessionClock
{
    private readonly TimeSpan _rotateAfter;
    private TimeSpan _openedAt;
    private bool _goAwaySeen;

    public SessionClock(TimeSpan rotateAfter) => _rotateAfter = rotateAfter;

    public void SessionOpened(TimeSpan now)
    {
        _openedAt = now;
        // Xoá cờ của phiên cũ. Không xoá thì phiên mới xoay ngay lập tức và app quay vòng.
        _goAwaySeen = false;
    }

    public void GoAwayReceived() => _goAwaySeen = true;

    public bool ShouldRotate(TimeSpan now) => _goAwaySeen || now - _openedAt >= _rotateAfter;
}
