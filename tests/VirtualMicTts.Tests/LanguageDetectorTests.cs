using VirtualMicTts.Tts;
using Xunit;

namespace VirtualMicTts.Tests;

public class LanguageDetectorTests
{
    private const double Threshold = 0.05;

    [Fact]
    public void Detect_CauVietCoDau_TraVeVi()
    {
        Assert.Equal("vi", LanguageDetector.Detect("Tôi cần đọc đoạn văn bản này.", Threshold));
    }

    [Fact]
    public void Detect_CauAnhThuan_TraVeEn()
    {
        Assert.Equal("en", LanguageDetector.Detect("Please read this sentence aloud.", Threshold));
    }

    [Fact]
    public void Detect_CauVietLanThuatNguAnh_TraVeVi()
    {
        // Đây là trường hợp trung tâm của spec §3.2: tỷ lệ dấu thấp nhưng khác 0 thì vẫn phải
        // chọn giọng Việt, vì giọng Anh đọc chữ Việt là hỏng không cứu được, còn giọng Việt đọc
        // chữ Anh thì Typeless nghe được.
        const string text = "Tôi cần deploy cái service này lên production trước sprint review.";

        Assert.Equal("vi", LanguageDetector.Detect(text, Threshold));
    }

    [Fact]
    public void Detect_ChiMotChuCoDauGiuaCauAnhDai_VanTraVeVi_NeuVuotNguong()
    {
        // "ở" phân rã thành o + horn + hook = 2 dấu trên 6 chữ cái = 33% > 5%.
        Assert.Equal("vi", LanguageDetector.Detect("mở code", Threshold));
    }

    [Fact]
    public void Detect_DGachNgangMotMinh_TinhLaTinHieuViet()
    {
        // đ/Đ là chữ riêng (U+0111/U+0110), không phân rã khi Normalize nên phải đếm tay.
        // Nếu quên đếm nó, "do dang" kiểu này sẽ bị nhận là tiếng Anh.
        Assert.Equal("vi", LanguageDetector.Detect("đang chay", Threshold));
    }

    [Fact]
    public void Detect_TyLeDungBangNguong_TraVeVi()
    {
        // 1 dấu / 20 chữ cái = 0,05 đúng bằng ngưỡng. Hợp đồng dùng >= nên phải ra "vi".
        Assert.Equal("vi", LanguageDetector.Detect("abcdefghijklmnopqrsà", 0.05));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345 67890 !!! ???")]
    [InlineData(null)]
    public void Detect_KhongCoChuCaiNao_TraVeEn_KhongNem(string? text)
    {
        // Không được chia cho 0. Trả "en" là lựa chọn an toàn: không có chữ thì đọc gì cũng như nhau.
        Assert.Equal("en", LanguageDetector.Detect(text, Threshold));
    }

    [Fact]
    public void Detect_NguongBang0_MoiVanBanCoChuCaiDeuLaVi()
    {
        Assert.Equal("vi", LanguageDetector.Detect("plain english", 0.0));
    }

    [Fact]
    public void Detect_NguongBang1_ChiVanBanToanDauMoiLaVi()
    {
        Assert.Equal("en", LanguageDetector.Detect("Tôi cần đọc", 1.0));
    }

    [Fact]
    public void Detect_ChuHoaCoDau_DemNhuChuThuong()
    {
        Assert.Equal("vi", LanguageDetector.Detect("TÔI CẦN ĐỌC", Threshold));
    }
}
