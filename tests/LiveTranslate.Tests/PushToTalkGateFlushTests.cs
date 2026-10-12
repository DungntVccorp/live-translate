using LiveTranslate.Core;
using Xunit;

namespace LiveTranslate.Tests;

public class PushToTalkGateFlushTests
{
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static PushToTalkGate Gate(int tailMs = 300, int flushMs = 1000) => new(Ms(tailMs), Ms(flushMs));

    [Fact]
    public void Het_duoi_thi_flush_du_thoi_gian_roi_moi_het_luot()
    {
        var gate = Gate();
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(100)));      // mốc nhả
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(399)));      // còn trong đuôi
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(400)));     // hết đuôi
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(1399)));    // còn trong 1000 ms flush
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(1400)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(1500)));
    }

    [Fact]
    public void Giu_lai_giua_flush_thi_tiep_tuc_luot_cu_va_luot_sau_van_flush()
    {
        var gate = Gate();
        gate.Next(true, Ms(0));
        gate.Next(false, Ms(100));
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(500)));
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(600)));       // giữ lại: cùng lượt
        Assert.Equal(TalkDecision.Send, gate.Next(false, Ms(700)));      // mốc nhả MỚI
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(1000)));
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(2000)));
        Assert.Equal(TalkDecision.Drop, gate.Next(false, Ms(2100)));
    }

    [Fact]
    public void Duoi_bang_khong_thi_flush_ngay_khi_nha()
    {
        var gate = Gate(tailMs: 0, flushMs: 200);
        Assert.Equal(TalkDecision.Send, gate.Next(true, Ms(0)));
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(100)));
        Assert.Equal(TalkDecision.Flush, gate.Next(false, Ms(299)));
        Assert.Equal(TalkDecision.EndTurn, gate.Next(false, Ms(300)));
    }
}
