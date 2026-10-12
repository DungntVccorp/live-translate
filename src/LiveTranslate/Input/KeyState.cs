using System.Runtime.InteropServices;

namespace LiveTranslate.Input;

/// <summary>
/// Phím có đang bị giữ không, hỏi thẳng trạng thái bàn phím vật lý.
/// </summary>
/// <remarks>
/// GetAsyncKeyState gọi được từ thread bất kỳ và không cần message loop hay đăng ký hotkey, nên
/// vòng gửi của engine hỏi được mỗi 100 ms. Đổi lại phím KHÔNG bị nuốt: nó vẫn tới app đang focus.
/// </remarks>
internal static class KeyState
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    /// <summary>Bit cao = đang giữ. Bit thấp ("đã nhấn từ lần hỏi trước") không đáng tin, bỏ qua.</summary>
    public static bool IsDown(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;
}
