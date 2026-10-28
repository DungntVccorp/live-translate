using LiveTranslate;
using Xunit;

namespace LiveTranslate.Tests;

public class FileTranslateTests
{
    [Fact]
    public void TranslationText_noi_cac_manh_DICH_va_bo_dong_khac()
    {
        var lines = new[]
        {
            "[     0.1s] bắt a.mp3 → phát a.en.wav",
            "[     2.0s] GỐC  [vi] Xin chào",
            "[     2.5s] DỊCH Hello",
            "[     3.0s] DỊCH  everyone.",
        };

        Assert.Equal("Hello everyone.", FileTranslate.TranslationText(lines));
    }
}
