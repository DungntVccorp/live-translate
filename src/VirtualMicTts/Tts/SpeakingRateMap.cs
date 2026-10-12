namespace VirtualMicTts.Tts;

/// <summary>
/// Chuyển thang tốc độ của <see cref="ITtsEngine.SetRate"/> (-10..10, kiểu SAPI) sang
/// <c>SpeechSynthesizer.Options.SpeakingRate</c> của WinRT.
/// </summary>
/// <remarks>
/// WinRT cho phép 0.5..6.0, nhưng ở đây chỉ dùng tới 3.0. Lý do: audio này nuôi một bộ ASR
/// chứ không nuôi tai người, và đọc quá nhanh làm giảm độ chính xác phiên âm — nên phần trên
/// của dải mà API cho phép là giá trị không dùng được cho mục đích của app.
///
/// Hai nửa có độ dốc khác nhau vì 1.0 là điểm neo "tốc độ bình thường" và nó không nằm giữa
/// 0.5 và 3.0. Nửa âm trải 0.5..1.0, nửa dương trải 1.0..3.0.
/// </remarks>
public static class SpeakingRateMap
{
    private const double Normal = 1.0;
    private const double Slowest = 0.5;
    private const double Fastest = 3.0;

    public static double ToSpeakingRate(int rate)
    {
        var clamped = Math.Clamp(rate, -10, 10);

        return clamped <= 0
            ? Normal + clamped * ((Normal - Slowest) / 10.0)
            : Normal + clamped * ((Fastest - Normal) / 10.0);
    }
}
