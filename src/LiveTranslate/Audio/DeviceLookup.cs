using NAudio.CoreAudioApi;
using VirtualMicTts.Audio;

namespace LiveTranslate.Audio;

/// <summary>
/// Tìm endpoint phát theo chuỗi khớp tên.
/// </summary>
/// <remarks>
/// Dùng lại <see cref="DeviceMatcher"/> của thư viện chung cho phần logic khớp tên, nhưng tự
/// liệt kê thiết bị: <c>IAudioOutputDevice</c> được nặn cho phát một lượt rồi kết thúc, còn ở
/// đây cần <see cref="MMDevice"/> thô để mở <c>WasapiLoopbackCapture</c> và để giữ một
/// <c>WasapiOut</c> sống suốt buổi.
/// </remarks>
public static class DeviceLookup
{
    /// <summary>Trả về null nếu không có thiết bị nào khớp. KHÔNG được tự chọn bừa thiết bị khác.</summary>
    public static MMDevice? FindRender(MMDeviceEnumerator enumerator, string match)
    {
        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        var index = DeviceMatcher.FindIndex(devices.Select(d => d.FriendlyName).ToList(), match);

        for (var i = 0; i < devices.Count; i++)
        {
            if (i != index) devices[i].Dispose();
        }

        return index < 0 ? null : devices[index];
    }

    /// <summary>Để báo lỗi cho người dùng biết máy đang có những gì.</summary>
    public static IReadOnlyList<string> ActiveRenderNames(MMDeviceEnumerator enumerator)
    {
        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        var names = devices.Select(d => d.FriendlyName).ToList();
        foreach (var d in devices) d.Dispose();
        return names;
    }
}
