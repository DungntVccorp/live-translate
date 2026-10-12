using LiveTranslate.Core;
using Xunit;

namespace LiveTranslate.Tests;

public class SessionClockTests
{
    private static readonly TimeSpan RotateAfter = TimeSpan.FromSeconds(510);

    private static SessionClock Opened(TimeSpan at)
    {
        var clock = new SessionClock(RotateAfter);
        clock.SessionOpened(at);
        return clock;
    }

    [Fact]
    public void Chua_toi_han_thi_khong_xoay()
    {
        var clock = Opened(TimeSpan.Zero);
        Assert.False(clock.ShouldRotate(TimeSpan.FromSeconds(509)));
    }

    [Fact]
    public void Dung_han_thi_xoay()
    {
        var clock = Opened(TimeSpan.Zero);
        Assert.True(clock.ShouldRotate(TimeSpan.FromSeconds(510)));
    }

    [Fact]
    public void Han_tinh_tu_luc_phien_mo_chu_khong_phai_tu_luc_app_chay()
    {
        // Phiên thứ hai mở ở giây 600 thì hạn của nó là 1110, không phải 510.
        var clock = Opened(TimeSpan.FromSeconds(600));
        Assert.False(clock.ShouldRotate(TimeSpan.FromSeconds(1109)));
        Assert.True(clock.ShouldRotate(TimeSpan.FromSeconds(1110)));
    }

    [Fact]
    public void goAway_kich_xoay_ngay_lap_tuc()
    {
        // Lưới an toàn: nếu Google rút ngắn mốc xuống dưới 510s thì đây là thứ cứu.
        var clock = Opened(TimeSpan.Zero);
        clock.GoAwayReceived();
        Assert.True(clock.ShouldRotate(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Mo_phien_moi_thi_xoa_co_goAway_cua_phien_cu()
    {
        var clock = Opened(TimeSpan.Zero);
        clock.GoAwayReceived();
        clock.SessionOpened(TimeSpan.FromSeconds(600));
        Assert.False(clock.ShouldRotate(TimeSpan.FromSeconds(601)));
    }

    [Fact]
    public void Mot_phien_khong_xoay_hai_lan_vi_co_cu_sot_lai()
    {
        // Sau khi xoay, phiên mới phải sống trọn 510s của nó.
        var clock = Opened(TimeSpan.Zero);
        Assert.True(clock.ShouldRotate(TimeSpan.FromSeconds(510)));
        clock.SessionOpened(TimeSpan.FromSeconds(511));
        Assert.False(clock.ShouldRotate(TimeSpan.FromSeconds(900)));
    }
}
