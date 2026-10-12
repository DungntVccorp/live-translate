using NAudio.CoreAudioApi;
using VirtualMicTts.Audio;

namespace LiveTranslate.Audio;

/// <summary>
/// Tìm endpoint theo chuỗi khớp tên, trong danh sách PHÁT (<see cref="DataFlow.Render"/>) hoặc
/// THU (<see cref="DataFlow.Capture"/>).
/// </summary>
/// <remarks>
/// Dùng lại <see cref="DeviceMatcher"/> của thư viện chung cho phần logic khớp tên, nhưng tự
/// liệt kê thiết bị: <c>IAudioOutputDevice</c> được nặn cho phát một lượt rồi kết thúc, còn ở
/// đây cần <see cref="MMDevice"/> thô để mở <c>WasapiCapture</c>/<c>WasapiLoopbackCapture</c> và
/// để giữ một <c>WasapiOut</c> sống suốt buổi.
/// </remarks>
public static class DeviceLookup
{
    /// <summary>Trả về null nếu không có thiết bị nào khớp. KHÔNG được tự chọn bừa thiết bị khác.</summary>
    public static MMDevice? Find(MMDeviceEnumerator enumerator, DataFlow flow, string match)
    {
        var devices = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active).ToList();
        var index = DeviceMatcher.FindIndex(devices.Select(d => d.FriendlyName).ToList(), match);

        for (var i = 0; i < devices.Count; i++)
        {
            if (i != index) devices[i].Dispose();
        }

        return index < 0 ? null : devices[index];
    }

    /// <summary>Để báo lỗi và dựng menu chọn thiết bị.</summary>
    public static IReadOnlyList<string> ActiveNames(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        var devices = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active).ToList();
        var names = devices.Select(d => d.FriendlyName).ToList();
        foreach (var d in devices) d.Dispose();
        return names;
    }
}
