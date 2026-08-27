using VirtualMicTts.Tts;
using Xunit;

namespace VirtualMicTts.Tests;

public class SpeakingRateMapTests
{
    [Fact]
    public void ToSpeakingRate_0_TraVe1_TocDoBinhThuong()
    {
        Assert.Equal(1.0, SpeakingRateMap.ToSpeakingRate(0), 6);
    }

    [Fact]
    public void ToSpeakingRate_BienDuoi_TraVe05()
    {
        Assert.Equal(0.5, SpeakingRateMap.ToSpeakingRate(-10), 6);
    }

    [Fact]
    public void ToSpeakingRate_BienTren_TraVe30()
    {
        Assert.Equal(3.0, SpeakingRateMap.ToSpeakingRate(10), 6);
    }

    [Fact]
    public void ToSpeakingRate_NuaAm_ChiaDeuTu05Den1()
    {
        // Hai nửa có độ dốc khác nhau nên phải test riêng từng nửa, không chỉ hai đầu.
        Assert.Equal(0.75, SpeakingRateMap.ToSpeakingRate(-5), 6);
    }

    [Fact]
    public void ToSpeakingRate_NuaDuong_ChiaDeuTu1Den30()
    {
        Assert.Equal(2.0, SpeakingRateMap.ToSpeakingRate(5), 6);
    }

    [Theory]
    [InlineData(-999, 0.5)]
    [InlineData(999, 3.0)]
    [InlineData(-11, 0.5)]
    [InlineData(11, 3.0)]
    public void ToSpeakingRate_NgoaiDai_BiKep(int rate, double expected)
    {
        Assert.Equal(expected, SpeakingRateMap.ToSpeakingRate(rate), 6);
    }

    [Fact]
    public void ToSpeakingRate_LuonNamTrongDaiWinRtChoPhep()
    {
        // WinRT SpeakingRate chỉ nhận 0.5..6.0; ra ngoài là ArgumentException lúc chạy.
        for (var rate = -20; rate <= 20; rate++)
        {
            var result = SpeakingRateMap.ToSpeakingRate(rate);
            Assert.InRange(result, 0.5, 6.0);
        }
    }

    [Fact]
    public void ToSpeakingRate_TangDan_KhongGiamOBatKyDiemNao()
    {
        var previous = SpeakingRateMap.ToSpeakingRate(-10);
        for (var rate = -9; rate <= 10; rate++)
        {
            var current = SpeakingRateMap.ToSpeakingRate(rate);
            Assert.True(current > previous,
                $"rate={rate} cho {current} không lớn hơn giá trị trước {previous}");
            previous = current;
        }
    }
}
