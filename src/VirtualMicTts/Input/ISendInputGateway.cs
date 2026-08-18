namespace VirtualMicTts.Input;

/// <summary>Cờ của KEYBDINPUT.dwFlags trong Win32.</summary>
[Flags]
public enum InputEventFlags : uint
{
    KeyDown = 0x0000,
    ExtendedKey = 0x0001,
    KeyUp = 0x0002,
    ScanCode = 0x0008,
}

public readonly record struct InputEvent(ushort ScanCode, ushort VirtualKeyCode, InputEventFlags Flags);

/// <summary>Bọc quanh SendInput để phần dựng chuỗi phím test được mà không bơm phím thật.</summary>
public interface ISendInputGateway
{
    /// <returns>Số sự kiện Windows chấp nhận. Nhỏ hơn độ dài mảng nghĩa là bị chặn.</returns>
    uint Send(InputEvent[] events);
}
