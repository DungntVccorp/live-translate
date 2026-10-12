namespace VirtualMicTts.Input;

/// <summary>
/// Hỏi xem người dùng còn đang giữ vật lý phím modifier nào không.
/// </summary>
/// <remarks>
/// Cần thiết vì SendInput bơm phím vào cùng luồng input với bàn phím thật: nếu Ctrl/Alt của
/// phím tắt kích hoạt còn đang được giữ, phím synthetic sẽ tới ứng dụng đích dưới dạng
/// Ctrl+Alt+&lt;phím&gt; thay vì &lt;phím&gt; trơn, và ứng dụng đích sẽ không khớp phím tắt của nó.
/// </remarks>
public interface IModifierKeyProbe
{
    /// <summary>true nếu bất kỳ phím Ctrl/Alt/Shift/Win nào đang được giữ vật lý.</summary>
    bool AnyModifierHeld();
}
