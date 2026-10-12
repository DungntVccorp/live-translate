using System.Globalization;
using System.Text;

namespace LiveTranslate;

/// <summary>
/// Ghi transcript gốc và transcript dịch ra file, một file mỗi lần bật.
/// </summary>
/// <remarks>
/// API trả hai transcript này miễn phí cùng audio. Chúng là phương tiện chẩn đoán duy nhất
/// tách bạch được "không nghe thấy gì" với "không dịch được" — bỏ chúng đi là mù.
/// </remarks>
public sealed class TranscriptLog : IDisposable
{
    private readonly StreamWriter _writer;
    private readonly object _gate = new();
    private bool _disposed;

    private TranscriptLog(string path, StreamWriter writer)
    {
        Path = path;
        _writer = writer;
    }

    public string Path { get; }

    /// <param name="suffix">Tên chiều ("nghe"/"noi"). Hai chiều bật cùng giây không được đè file nhau.</param>
    public static string FileNameFor(DateTime at, string? suffix = null) =>
        at.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture)
        + (string.IsNullOrEmpty(suffix) ? "" : "_" + suffix)
        + ".log";

    public static TranscriptLog Create(string directory, DateTime now, string? suffix = null)
    {
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, FileNameFor(now, suffix));

        // UTF-8 tường minh: transcript là tiếng Việt có dấu, và codepage mặc định của Windows
        // sẽ biến chúng thành cháo chữ.
        var writer = new StreamWriter(path, append: true, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true))
        {
            AutoFlush = true,   // app có thể bị tắt đột ngột; log mất là mất chẩn đoán
        };

        return new TranscriptLog(path, writer);
    }

    /// <summary>Ghi từ nhiều thread: vòng nhận và vòng gửi cùng gọi.</summary>
    public void Line(string text)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _writer.WriteLine(text);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _writer.Dispose();
        }
    }
}
