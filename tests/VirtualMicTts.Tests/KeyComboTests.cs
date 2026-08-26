using VirtualMicTts.Input;
using Xunit;

namespace VirtualMicTts.Tests;

public class KeyComboTests
{
    [Fact]
    public void Parse_ToHopCoModifier()
    {
        Assert.True(KeyCombo.TryParse("Ctrl+Alt+S", out var combo, out var error));
        Assert.Null(error);
        Assert.Equal(KeyModifiers.Ctrl | KeyModifiers.Alt, combo!.Modifiers);
        Assert.Equal(VirtualKey.S, combo.Key);
    }

    [Fact]
    public void Parse_RightAlt_LaPhimChinh_KhongPhaiModifier()
    {
        Assert.True(KeyCombo.TryParse("RAlt", out var combo, out _));
        Assert.Equal(KeyModifiers.None, combo!.Modifiers);
        Assert.Equal(VirtualKey.RightAlt, combo.Key);
    }

    [Fact]
    public void Parse_RightAlt_KhacLeftAlt()
    {
        KeyCombo.TryParse("RAlt", out var right, out _);
        KeyCombo.TryParse("LAlt", out var left, out _);
        Assert.NotEqual(right, left);
    }

    [Theory]
    [InlineData("ralt")]
    [InlineData("RALT")]
    [InlineData("  RAlt  ")]
    public void Parse_KhongPhanBietHoaThuongVaKhoangTrang(string text)
    {
        Assert.True(KeyCombo.TryParse(text, out var combo, out _));
        Assert.Equal(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt), combo);
    }

    [Fact]
    public void Parse_PhimF()
    {
        Assert.True(KeyCombo.TryParse("F5", out var combo, out _));
        Assert.Equal(VirtualKey.F5, combo!.Key);
    }

    [Theory]
    [InlineData("Insert")]
    [InlineData("insert")]
    [InlineData("INS")]
    [InlineData("Ins")]
    public void Parse_PhimInsert_VoiCaDangTen(string text)
    {
        Assert.True(KeyCombo.TryParse(text, out var combo, out _));
        Assert.Equal(VirtualKey.Insert, combo!.Key);
        Assert.Equal(KeyModifiers.None, combo.Modifiers);
    }

    [Theory]
    [InlineData("", "rỗng")]
    [InlineData("   ", "rỗng")]
    [InlineData("Ctrl", "Thiếu phím chính")]
    [InlineData("Ctrl+A+B", "một phím chính")]
    [InlineData("Ctrl+Khongtontai", "Không nhận ra phím")]
    public void Parse_TuChoiDauVaoSai(string text, string phanCuaThongBaoLoi)
    {
        Assert.False(KeyCombo.TryParse(text, out var combo, out var error));
        Assert.Null(combo);
        Assert.Contains(phanCuaThongBaoLoi, error);
    }

    [Fact]
    public void Parse_TuChoiNull()
    {
        Assert.False(KeyCombo.TryParse(null, out _, out var error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("Ctrl+Alt+S")]
    [InlineData("RAlt")]
    [InlineData("Ctrl+Shift+F12")]
    [InlineData("Insert")]
    public void ToString_KhopVoiChuoiDaParse(string text)
    {
        Assert.True(KeyCombo.TryParse(text, out var combo, out _));
        Assert.Equal(text, combo!.ToString());
    }

    [Fact]
    public void BangNhau_KhiCungModifierVaKey()
    {
        KeyCombo.TryParse("Alt+Ctrl+S", out var a, out _);
        KeyCombo.TryParse("Ctrl+Alt+S", out var b, out _);
        Assert.Equal(a, b);
    }
}
