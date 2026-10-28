using System.Globalization;
using System.Text;
using LiveTranslate.Audio;
using NAudio.CoreAudioApi;

namespace LiveTranslate;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        if (args.Length > 0 && args[0] == "--probe")
        {
            RunProbe(args);
            return;
        }

        var settingsPath = Path.Combine(AppContext.BaseDirectory, "settings.json");

        switch (args.FirstOrDefault())
        {
            case "--file" when args.Length > 1:
                FileTranslate.Run(args[1], settingsPath);
                return;
            case "--register":
                FileTranslate.Register();
                return;
            case "--unregister":
                FileTranslate.Unregister();
                return;
        }

        using var tray = new TrayApp(settingsPath);
        Application.Run();
    }

    private static void RunProbe(string[] args)
    {
        var match = args.Length > 1 ? args[1] : "CABLE Input";
        var seconds = args.Length > 2
            ? int.Parse(args[2], CultureInfo.InvariantCulture)
            : 12;

        using var enumerator = new MMDeviceEnumerator();
        var device = DeviceLookup.Find(enumerator, DataFlow.Render, match);

        if (device is null)
        {
            var danhSach = string.Join("\n  ", DeviceLookup.ActiveNames(enumerator, DataFlow.Render));
            WriteProbeResult($"Không tìm thấy thiết bị khớp \"{match}\".\n\nĐang có:\n  {danhSach}\n");
            return;
        }

        var result = DeviceProbe.Measure(device, TimeSpan.FromSeconds(seconds));
        device.Dispose();

        WriteProbeResult(
            $"Thiết bị     : {result.DeviceName}\n"
            + $"Định dạng    : {result.Format}\n"
            + $"Byte bắt được: {result.Bytes:N0} trong {seconds}s\n"
            + $"Biên độ đỉnh : {result.Peak:N4}\n");
    }

    /// <summary>
    /// Ghi ra file chứ KHÔNG hiện hộp thoại.
    /// </summary>
    /// <remarks>
    /// Đây là đường chẩn đoán dòng lệnh: nó phải chạy xong và thoát mà không cần ai bấm nút,
    /// nếu không thì script và quy trình tự động sẽ treo ở hộp thoại. Đường tương tác có hộp
    /// thoại là menu "Kiểm tra thiết bị" trong khay hệ thống (Task 9), dùng chung
    /// <c>DeviceProbe</c> nhưng khác chỗ hiển thị.
    /// </remarks>
    private static void WriteProbeResult(string text)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "probe-result.txt");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }
}
