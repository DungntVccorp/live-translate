using System.Runtime.InteropServices;

namespace VirtualMicTts.Input;

/// <summary>
/// Clipboard API của WinForms bắt buộc chạy trên STA thread. Dựng thread riêng cho mỗi
/// lần đọc thay vì dựa vào apartment state của thread gọi.
/// </summary>
public sealed class WindowsClipboardReader : IClipboardReader
{
    public NormalizedText? Read(int maxChars)
    {
        string? raw = null;

        var thread = new Thread(() =>
        {
            try
            {
                if (Clipboard.ContainsText()) raw = Clipboard.GetText();
            }
            catch (ExternalException)
            {
                // Clipboard đang bị process khác giữ. Coi như không có gì để đọc.
                raw = null;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(2));

        return TextNormalizer.Normalize(raw, maxChars);
    }
}
