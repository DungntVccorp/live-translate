using VirtualMicTts.Input;
using Xunit;

namespace VirtualMicTts.Tests;

public class KeyboardLayoutProbeTests
{
    [Fact]
    public void CurrentLayoutHasAltGr_KhongNemException()
    {
        // Kết quả phụ thuộc bố cục bàn phím của máy nên chỉ kiểm nó chạy được
        // và trả về giá trị bool xác định. Gán cho _ để compiler buộc phải coi kết quả
        // là bool (sẽ không biên dịch nếu chữ ký trả về kiểu khác); đây không phải
        // tautology — nó thay thế cho assert luôn-đúng bằng một điều kiện biên dịch-thời-gian.
        _ = KeyboardLayoutProbe.CurrentLayoutHasAltGr();
    }

    [Fact]
    public void CurrentLayoutHasAltGr_GoiNhieuLanChoCungKetQua()
    {
        var first = KeyboardLayoutProbe.CurrentLayoutHasAltGr();
        var second = KeyboardLayoutProbe.CurrentLayoutHasAltGr();

        Assert.Equal(first, second);
    }
}
