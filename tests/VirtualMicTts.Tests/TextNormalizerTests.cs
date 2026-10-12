using VirtualMicTts.Input;
using Xunit;

namespace VirtualMicTts.Tests;

public class TextNormalizerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n  \r\n ")]
    public void Normalize_DauVaoRong_TraVeNull(string? raw)
    {
        Assert.Null(TextNormalizer.Normalize(raw, 2000));
    }

    [Fact]
    public void Normalize_GiuNguyenCauBinhThuong()
    {
        var result = TextNormalizer.Normalize("Hello world.", 2000);

        Assert.NotNull(result);
        Assert.Equal("Hello world.", result!.Text);
        Assert.False(result.WasTruncated);
    }

    [Fact]
    public void Normalize_GopKhoangTrangLienTiep()
    {
        var result = TextNormalizer.Normalize("Hello     world\t\tagain", 2000);

        Assert.Equal("Hello world again", result!.Text);
    }

    [Fact]
    public void Normalize_GiuKyTuXuongDong()
    {
        var result = TextNormalizer.Normalize("Dong mot\r\nDong hai", 2000);

        Assert.Equal("Dong mot\nDong hai", result!.Text);
    }

    [Fact]
    public void Normalize_GopNhieuDongTrongLienTiepThanhMot()
    {
        var result = TextNormalizer.Normalize("A\n\n\n\n\nB", 2000);

        Assert.Equal("A\n\nB", result!.Text);
    }

    [Fact]
    public void Normalize_LoaiBoKyTuDieuKhien()
    {
        var result = TextNormalizer.Normalize("He\u0000llo\u0007 world\u001b", 2000);

        Assert.Equal("Hello world", result!.Text);
    }

    [Fact]
    public void Normalize_TrimHaiDauVaTrimTungDong()
    {
        var result = TextNormalizer.Normalize("  A  \n   B   \n  ", 2000);

        Assert.Equal("A\nB", result!.Text);
    }

    [Fact]
    public void Normalize_CatTaiRanhGioiCau()
    {
        var raw = "Cau mot. Cau hai. Cau ba rat dai va bi cat.";

        var result = TextNormalizer.Normalize(raw, 20);

        Assert.True(result!.WasTruncated);
        Assert.Equal("Cau mot. Cau hai.", result.Text);
    }

    [Fact]
    public void Normalize_KhongCoRanhGioiCau_CatTaiRanhGioiTu()
    {
        var raw = "mot hai ba bon nam sau bay";

        var result = TextNormalizer.Normalize(raw, 15);

        Assert.True(result!.WasTruncated);
        Assert.Equal("mot hai ba bon", result.Text);
    }

    [Fact]
    public void Normalize_MotTuDuyNhatQuaDai_CatCung()
    {
        var raw = new string('x', 50);

        var result = TextNormalizer.Normalize(raw, 10);

        Assert.True(result!.WasTruncated);
        Assert.Equal(10, result.Text.Length);
    }

    [Fact]
    public void Normalize_DoDaiBangDungMaxChars_KhongCat()
    {
        var result = TextNormalizer.Normalize("1234567890", 10);

        Assert.False(result!.WasTruncated);
        Assert.Equal("1234567890", result.Text);
    }

    [Fact]
    public void Normalize_XuongDongCungLaRanhGioiCau()
    {
        var raw = "Dong mot\nDong hai va phan con lai rat dai";

        var result = TextNormalizer.Normalize(raw, 12);

        Assert.True(result!.WasTruncated);
        Assert.Equal("Dong mot", result.Text);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Normalize_MaxCharsKhongDuong_TraVeNull(int maxChars)
    {
        var result = TextNormalizer.Normalize("Hello", maxChars);

        Assert.Null(result);
    }
}
