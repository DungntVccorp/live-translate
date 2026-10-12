namespace LiveTranslate.Core;

public enum TalkDecision
{
    /// <summary>Bỏ chunk này: không ai đang nói.</summary>
    Drop,

    /// <summary>Gửi chunk này (vẫn còn qua <see cref="EnergyGate"/> phía sau).</summary>
    Send,

    /// <summary>
    /// Gửi chunk TOÀN SỐ 0 thay cho chunk này (bỏ qua <see cref="EnergyGate"/>): đẩy server trả
    /// nốt câu cuối. Không bao giờ gửi tiếng mic thật trong pha này.
    /// </summary>
    Flush,

    /// <summary>Bỏ chunk này: lượt nói vừa hết. Đúng một lần sau mỗi lượt.</summary>
    EndTurn,
}

/// <summary>
/// Quyết định chunk nào của chiều nói được gửi, theo trạng thái phím push-to-talk.
/// </summary>
/// <remarks>
/// Có <b>đuôi</b> vì mic trễ vài chục mili-giây và người ta hay nhả phím trước khi dứt âm cuối.
/// Có pha <see cref="TalkDecision.Flush"/> vì dừng gửi đột ngột thì server giữ câu cuối lại chờ
/// thêm tiếng — và trả nó ra ở ĐẦU lượt sau. <c>audioStreamEnd</c> không có tác dụng trên model
/// live-translate; im lặng thật thì có. Xem spec chiều nói §4.2 và kết quả spike.
/// Không giữ đồng hồ riêng: thời điểm do người gọi đưa vào, nên test không cần chờ thật.
/// </remarks>
public sealed class PushToTalkGate
{
    private readonly TimeSpan _tail;
    private readonly TimeSpan _flush;
    private bool _inTurn;
    private TimeSpan? _releasedAt;

    /// <param name="flush">Thời gian gửi số 0 sau đuôi. 0 = báo hết lượt ngay khi hết đuôi.</param>
    public PushToTalkGate(TimeSpan tail, TimeSpan flush = default)
    {
        _tail = tail;
        _flush = flush;
    }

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
        var sinceRelease = now - _releasedAt.Value;
        if (sinceRelease < _tail) return TalkDecision.Send;
        if (sinceRelease < _tail + _flush) return TalkDecision.Flush;

        _inTurn = false;
        _releasedAt = null;
        return TalkDecision.EndTurn;
    }
}
