using VirtualMicTts.Input;
using VirtualMicTts.Tests.Fakes;
using Xunit;

namespace VirtualMicTts.Tests;

public class HotkeySenderTests
{
    private const ushort AltScanCode = 0x38;

    [Fact]
    public void BuildEvents_RightAlt_DungScancodeVaCoExtended()
    {
        var events = HotkeySender.BuildEvents(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt));

        Assert.Equal(2, events.Length);

        Assert.Equal(AltScanCode, events[0].ScanCode);
        Assert.Equal(0, events[0].VirtualKeyCode);
        Assert.Equal(InputEventFlags.ScanCode | InputEventFlags.ExtendedKey, events[0].Flags);

        Assert.Equal(AltScanCode, events[1].ScanCode);
        Assert.Equal(InputEventFlags.ScanCode | InputEventFlags.ExtendedKey | InputEventFlags.KeyUp,
                     events[1].Flags);
    }

    [Fact]
    public void BuildEvents_RightAlt_KhongDungVirtualKeyCode()
    {
        // Nếu gửi bằng virtual-key code, Windows hiểu thành Alt trái và tool đích không nhận.
        var events = HotkeySender.BuildEvents(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt));

        Assert.All(events, e => Assert.True(e.Flags.HasFlag(InputEventFlags.ScanCode)));
        Assert.All(events, e => Assert.True(e.Flags.HasFlag(InputEventFlags.ExtendedKey)));
    }

    [Fact]
    public void BuildEvents_LeftAlt_DungVirtualKeyCode_KhongCoExtended()
    {
        var events = HotkeySender.BuildEvents(new KeyCombo(KeyModifiers.None, VirtualKey.LeftAlt));

        Assert.Equal(2, events.Length);
        Assert.Equal((ushort)VirtualKey.LeftAlt, events[0].VirtualKeyCode);
        Assert.False(events[0].Flags.HasFlag(InputEventFlags.ExtendedKey));
    }

    [Fact]
    public void BuildEvents_ToHopCoModifier_DungThuTuNhanVaNha()
    {
        var events = HotkeySender.BuildEvents(
            new KeyCombo(KeyModifiers.Ctrl | KeyModifiers.Shift, VirtualKey.M));

        Assert.Equal(6, events.Length);
        Assert.Equal((ushort)VirtualKey.LeftCtrl, events[0].VirtualKeyCode);
        Assert.Equal((ushort)VirtualKey.LeftShift, events[1].VirtualKeyCode);
        Assert.Equal((ushort)VirtualKey.M, events[2].VirtualKeyCode);

        Assert.Equal((ushort)VirtualKey.M, events[3].VirtualKeyCode);
        Assert.True(events[3].Flags.HasFlag(InputEventFlags.KeyUp));
        Assert.Equal((ushort)VirtualKey.LeftShift, events[4].VirtualKeyCode);
        Assert.True(events[4].Flags.HasFlag(InputEventFlags.KeyUp));
        Assert.Equal((ushort)VirtualKey.LeftCtrl, events[5].VirtualKeyCode);
        Assert.True(events[5].Flags.HasFlag(InputEventFlags.KeyUp));
    }

    [Fact]
    public void Press_GuiDungMotLoVaoGateway()
    {
        var gateway = new FakeSendInputGateway();
        var sender = new HotkeySender(gateway);

        sender.Press(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt));

        Assert.Single(gateway.Batches);
        Assert.Equal(2, gateway.Batches[0].Length);
    }

    [Fact]
    public void Press_WindowsChanBotSuKien_BanSuKienBlocked()
    {
        var gateway = new FakeSendInputGateway(acceptOnly: 0);
        var sender = new HotkeySender(gateway);
        string? thongBao = null;
        sender.Blocked += (_, m) => thongBao = m;

        sender.Press(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt));

        Assert.NotNull(thongBao);
        Assert.Contains("Administrator", thongBao);
    }

    [Fact]
    public void Press_WindowsNhanHet_KhongBanSuKienBlocked()
    {
        var gateway = new FakeSendInputGateway();
        var sender = new HotkeySender(gateway);
        var banRoi = false;
        sender.Blocked += (_, _) => banRoi = true;

        sender.Press(new KeyCombo(KeyModifiers.None, VirtualKey.RightAlt));

        Assert.False(banRoi);
    }
}
