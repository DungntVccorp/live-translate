namespace LiveTranslate.Core;

/// <summary>
/// Quyết định một chunk PCM 16-bit mono có đáng gửi lên API hay không.
/// </summary>
/// <remarks>
/// Đây không phải tối ưu, đây là lõi. Đo được trên máy đích: VB-CABLE giữ stream sống vĩnh viễn
/// và bơm silence ở full rate kể cả khi không có gì phát — khác hẳn endpoint phần cứng vốn im
/// hẳn khi rảnh. Không có lớp này thì client stream im lặng lên Gemini suốt cuộc họp.
/// Đo thực tế: chặn được 86,8% lưu lượng ở mật độ nói ~11%.
/// </remarks>
public sealed class EnergyGate
{
    private readonly float _threshold;
    private readonly TimeSpan _hangover;

    // Nullable chứ KHÔNG phải TimeSpan.MinValue: sw.Elapsed - TimeSpan.MinValue tràn TimeSpan
    // và ném OverflowException. Bẫy này đã làm chết một lần chạy spike.
    private TimeSpan? _lastVoice;

    public EnergyGate(float threshold, TimeSpan hangover)
    {
        _threshold = threshold;
        _hangover = hangover;
    }

    /// <summary>Biên độ đỉnh của chunk, theo tỉ lệ 0..1 của toàn thang.</summary>
    public static float Peak(ReadOnlySpan<byte> pcm16)
    {
        var peak = 0f;
        for (var i = 0; i + 2 <= pcm16.Length; i += 2)
        {
            var sample = Math.Abs(BitConverter.ToInt16(pcm16.Slice(i, 2)) / 32768f);
            if (sample > peak) peak = sample;
        }
        return peak;
    }

    /// <summary>
    /// Có gửi chunk này không. Phải LỚN HƠN ngưỡng mới tính là có tiếng — nếu chỉ cần bằng thì
    /// ngưỡng 0 sẽ cho cả im lặng tuyệt đối đi qua, tức là mất sạch tác dụng của cổng.
    /// </summary>
    public bool ShouldSend(ReadOnlySpan<byte> pcm16, TimeSpan now)
    {
        if (Peak(pcm16) > _threshold) _lastVoice = now;
        return _lastVoice is not null && now - _lastVoice.Value <= _hangover;
    }
}
