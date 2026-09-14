using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace LiveTranslate.Audio;

public sealed record ProbeResult(string DeviceName, string Format, long Bytes, float Peak);

/// <summary>
/// Đếm byte loopback và biên độ đỉnh trên một endpoint trong vài giây.
/// </summary>
/// <remarks>
/// Đây là công cụ chẩn đoán rẻ nhất cho mọi báo lỗi "không nghe thấy gì": nó tách bạch
/// "không có tiếng vào" với "có tiếng vào mà không dịch được". Đối chiếu với số đo ở spec §2.1.
/// </remarks>
public static class DeviceProbe
{
    public static ProbeResult Measure(MMDevice device, TimeSpan duration)
    {
        using var capture = new WasapiLoopbackCapture(device);

        var isFloat32 = capture.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat
                        && capture.WaveFormat.BitsPerSample == 32;

        long bytes = 0;
        var peak = 0f;

        capture.DataAvailable += (_, e) =>
        {
            bytes += e.BytesRecorded;
            if (!isFloat32) return;   // chỉ đọc được biên độ khi mix format đúng float32
            for (var i = 0; i + 4 <= e.BytesRecorded; i += 4)
            {
                var v = Math.Abs(BitConverter.ToSingle(e.Buffer, i));
                if (v > peak) peak = v;
            }
        };

        capture.StartRecording();
        Thread.Sleep(duration);
        capture.StopRecording();
        Thread.Sleep(300);   // chờ callback cuối cùng ráo

        return new ProbeResult(device.FriendlyName, capture.WaveFormat.ToString(), bytes, peak);
    }
}
