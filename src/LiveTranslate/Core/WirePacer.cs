namespace LiveTranslate.Core;

/// <summary>
/// Ngân sách gửi theo đồng hồ thực: không bao giờ được sản xuất nhanh hơn real-time.
/// </summary>
/// <remarks>
/// Đo được trên spike: chặn nhịp bằng mức đầy của buffer KHÔNG hoạt động, vì
/// <c>BufferedWaveProvider.ReadFully = true</c> khiến resampler tự đệm silence khi cạn và
/// không bao giờ trả 0 byte. Mà bỏ <c>ReadFully</c> cũng không được: <c>MediaFoundationTransform</c>
/// đóng băng vĩnh viễn ở trạng thái end-of-stream ngay khi nguồn trả 0 một lần. Hai cái bẫy
/// kẹp nhau, lối ra là đồng hồ. Bản sai đã gửi 213 kB/s thay vì 32 kB/s và chết quota ở giây 19.
///
/// Ngân sách theo thời gian trôi cũng chính là thứ cho phép đẩy bù sau khi xoay phiên: trong
/// lúc hở, đồng hồ vẫn chạy nên phần tồn đọng được gửi nốt thay vì mất.
/// </remarks>
public sealed class WirePacer
{
    /// <summary>16000 Hz × 2 byte mỗi mẫu. API bắt buộc định dạng này.</summary>
    public const int BytesPerSecond = 32000;

    private long _produced;

    public bool MayProduce(TimeSpan elapsed) => _produced < Due(elapsed);

    public void Produced(int bytes) => _produced += bytes;

    private static long Due(TimeSpan elapsed) => (long)(elapsed.TotalSeconds * BytesPerSecond);
}
