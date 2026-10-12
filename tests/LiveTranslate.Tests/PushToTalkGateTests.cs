using LiveTranslate.Core;
using Xunit;

namespace LiveTranslate.Tests;

public class PushToTalkGateTests
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static PushToTalkGate Gate(int tailMs = 300) => new(Ms(tailMs));

    [Fact]
    public void Chua_tung_giu_phim_thi_bo_het()
    {
        var gate = Gate();
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(0)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(5000)));
    }

    [Fact]
    public void Dang_giu_phim_thi_gui()
    {
        var gate = Gate();
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(100)));
    }

    [Fact]
    public void Nha_phim_thi_gui_not_duoi_roi_bao_het_luot_dung_mot_lan()
    {
        var gate = Gate();
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(100)));     // mốc nhả
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(399)));     // còn trong đuôi
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(400)));  // đủ 300 ms
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(500)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(600)));
    }

    [Fact]
    public void Giu_lai_giua_duoi_thi_tiep_tuc_luot_cu_khong_bao_het_luot()
    {
        var gate = Gate();
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(100)));
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(200)));      // giữ lại: đuôi xoá
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(300)));     // mốc nhả MỚI
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(500)));     // 200 ms < 300
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(600)));
    }

    [Fact]
    public void Duoi_bang_khong_thi_bao_het_luot_ngay_khi_nha()
    {
        var gate = Gate(tailMs: 0);
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(100)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(200)));
    }

    [Fact]
    public void Luot_thu_hai_cung_bao_het_luot()
    {
        var gate = Gate();
        gate.Next(true, Ms(0));
        gate.Next(false, Ms(100));
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(400)));

        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(1000)));
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(1100)));
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(1400)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(1500)));
    }
}
