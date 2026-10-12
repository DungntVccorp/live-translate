using System.Runtime.InteropServices;

namespace VirtualMicTts.Input;

/// <summary>
/// Phát hiện bố cục bàn phím dùng AltGr. Trên các bố cục đó Windows biến Alt phải thành
/// AltGr và tự sinh kèm Ctrl trái, nên tool đích có thể nhận Ctrl+Alt thay vì Alt.
/// </summary>
public static class KeyboardLayoutProbe
{
    /// <summary>Bit 1 = Shift, bit 2 = Ctrl, bit 4 = Alt trong giá trị trả về của VkKeyScanEx.</summary>
    private const int CtrlAndAlt = 0x02 | 0x04;

    public static bool CurrentLayoutHasAltGr()
    {
        var layout = GetKeyboardLayout(0);

        for (var code = 32; code < 256; code++)
        {
            var scan = VkKeyScanEx((char)code, layout);
            if (scan == -1) continue;

            var shiftState = (scan >> 8) & 0xFF;
            if ((shiftState & CtrlAndAlt) == CtrlAndAlt) return true;
        }

        return false;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern short VkKeyScanEx(char ch, IntPtr dwhkl);
}
