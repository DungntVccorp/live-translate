using System.Runtime.InteropServices;

namespace VirtualMicTts.Input;

public sealed class Win32ModifierKeyProbe : IModifierKeyProbe
{
    // Dùng các VK "gộp" (VK_CONTROL/VK_MENU/VK_SHIFT bao cả trái và phải) cộng hai phím Win.
    // Không tách trái/phải vì mục đích ở đây là "còn modifier nào đang giữ không", không phải
    // "modifier nào".
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;      // Alt
    private const int VkLeftWin = 0x5B;
    private const int VkRightWin = 0x5C;

    private static readonly int[] Modifiers =
        { VkShift, VkControl, VkMenu, VkLeftWin, VkRightWin };

    public bool AnyModifierHeld()
    {
        foreach (var vk in Modifiers)
        {
            // Bit 0x8000 là "đang được nhấn ngay lúc này". Bit thấp (0x0001) là "đã được nhấn kể
            // từ lần gọi trước" — cố ý KHÔNG dùng, vì nó luôn true sau khi người dùng vừa bấm
            // phím tắt và sẽ khiến vòng chờ không bao giờ kết thúc.
            if ((GetAsyncKeyState(vk) & 0x8000) != 0) return true;
        }

        return false;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
