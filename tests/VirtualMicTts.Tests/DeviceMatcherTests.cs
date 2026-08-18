using VirtualMicTts.Audio;
using Xunit;

namespace VirtualMicTts.Tests;

public class DeviceMatcherTests
{
    private static readonly string[] Devices =
    {
        "Speakers (Realtek(R) Audio)",
        "CABLE Input (VB-Audio Virtual Cable)",
        "Headphones (AB13X USB Audio)",
    };

    [Fact]
    public void FindIndex_KhopChuoiCon()
    {
        Assert.Equal(1, DeviceMatcher.FindIndex(Devices, "CABLE Input"));
    }

    [Theory]
    [InlineData("cable input")]
    [InlineData("CABLE INPUT")]
    [InlineData("Cable")]
    public void FindIndex_KhongPhanBietHoaThuong(string match)
    {
        Assert.Equal(1, DeviceMatcher.FindIndex(Devices, match));
    }

    [Fact]
    public void FindIndex_KhongTimThay_TraVeAmMot()
    {
        Assert.Equal(-1, DeviceMatcher.FindIndex(Devices, "Khong ton tai"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FindIndex_MatchRong_TraVeAmMot(string? match)
    {
        Assert.Equal(-1, DeviceMatcher.FindIndex(Devices, match));
    }

    [Fact]
    public void FindIndex_DanhSachRong_TraVeAmMot()
    {
        Assert.Equal(-1, DeviceMatcher.FindIndex(Array.Empty<string>(), "CABLE Input"));
    }

    [Fact]
    public void FindIndex_NhieuKetQuaKhop_TraVeCaiDauTien()
    {
        var devices = new[] { "CABLE Input A", "CABLE Input B" };

        Assert.Equal(0, DeviceMatcher.FindIndex(devices, "CABLE Input"));
    }
}
