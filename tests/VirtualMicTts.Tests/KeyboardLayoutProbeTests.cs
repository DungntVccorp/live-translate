using VirtualMicTts.Input;
using Xunit;

namespace VirtualMicTts.Tests;

public class KeyboardLayoutProbeTests
{
    [Fact]
    public void CurrentLayoutHasAltGr_KhongNemException()
    {
        // Kết quả phụ thuộc bố cục bàn phím của máy nên chỉ kiểm nó chạy được
        // và trả về giá trị bool xác định.
        var result = KeyboardLayoutProbe.CurrentLayoutHasAltGr();

        Assert.True(result || !result);
    }

    [Fact]
    public void CurrentLayoutHasAltGr_GoiNhieuLanChoCungKetQua()
    {
        var first = KeyboardLayoutProbe.CurrentLayoutHasAltGr();
        var second = KeyboardLayoutProbe.CurrentLayoutHasAltGr();

        Assert.Equal(first, second);
    }
}
