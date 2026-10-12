namespace LiveTranslate.Core;

public enum TalkDecision
{
    /// <summary>Bỏ chunk này: không ai đang nói.</summary>
    Drop,

    /// <summary>Gửi chunk này (vẫn còn qua <see cref="EnergyGate"/> phía sau).</summary>
    Send,

    /// <summary>Bỏ chunk này và báo server hết lượt nói. Đúng một lần sau mỗi lượt.</summary>
    EndTurn,
}

/// <summary>
/// Quyết định chunk nào của chiều nói được gửi, theo trạng thái phím push-to-talk.
/// </summary>
/// <remarks>
/// Có <b>đuôi</b> vì mic trễ vài chục mili-giây và người ta hay nhả phím trước khi dứt âm cuối.
/// Có <see cref="TalkDecision.EndTurn"/> vì dừng gửi đột ngột thì server không thấy câu đã hết
/// và có thể giữ câu cuối lại chờ thêm tiếng — xem spec chiều nói §4.2 và kết quả spike.
/// Không giữ đồng hồ riêng: thời điểm do người gọi đưa vào, nên test không cần chờ thật.
/// </remarks>
public sealed class PushToTalkGate
{
    private readonly TimeSpan _tail;
    private bool _inTurn;
    private TimeSpan? _releasedAt;

    public PushToTalkGate(TimeSpan tail) => _tail = tail;

    public TalkDecision Next(bool held, TimeSpan now)
    {
        if (held)
        {
            // Giữ lại giữa đuôi là CÙNG một lượt: xoá mốc nhả, không báo hết lượt.
            _inTurn = true;
            _releasedAt = null;
            return TalkDecision.Send;
        }

        if (!_inTurn) return TalkDecision.Drop;

        _releasedAt ??= now;
        if (now - _releasedAt.Value < _tail) return TalkDecision.Send;

        _inTurn = false;
        _releasedAt = null;
        return TalkDecision.EndTurn;
    }
}
