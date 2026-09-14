using LiveTranslate.Core;
using Xunit;

namespace LiveTranslate.Tests;

public class EnergyGateTests
{
    private const float Threshold = 0.005f;
    private static readonly TimeSpan Hangover = TimeSpan.FromMilliseconds(600);

    /// <summary>Chunk PCM 16-bit mono toàn số 0 — đúng thứ VB-CABLE bơm ra khi rảnh.</summary>
    private static byte[] Silence(int samples = 1600) => new byte[samples * 2];

    /// <summary>Chunk có biên độ đặt trước, tính theo tỉ lệ của toàn thang.</summary>
    private static byte[] Tone(float amplitude, int samples = 1600)
    {
        var pcm = new byte[samples * 2];
        var value = (short)(amplitude * short.MaxValue);
        for (var i = 0; i < samples; i++)
            BitConverter.GetBytes(value).CopyTo(pcm, i * 2);
        return pcm;
    }

    [Fact]
    public void Peak_cua_im_lang_tuyet_doi_la_khong()
    {
        Assert.Equal(0f, EnergyGate.Peak(Silence()));
    }

    [Fact]
    public void Peak_doc_dung_bien_do()
    {
        // Sai số cho phép vì short.MaxValue là 32767 còn chia thì dùng 32768.
        Assert.InRange(EnergyGate.Peak(Tone(0.5f)), 0.49f, 0.51f);
    }

    [Fact]
    public void Im_lang_thi_khong_gui()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        Assert.False(gate.ShouldSend(Silence(), TimeSpan.Zero));
    }

    [Fact]
    public void Co_tieng_thi_gui()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        Assert.True(gate.ShouldSend(Tone(0.9f), TimeSpan.Zero));
    }

    [Fact]
    public void Bien_do_dung_bang_nguong_thi_khong_tinh_la_tieng()
    {
        // Chặt hơn: phải LỚN HƠN ngưỡng. Nếu không thì một ngưỡng 0 sẽ cho cả im lặng đi qua.
        var gate = new EnergyGate(threshold: 0.5f, Hangover);
        Assert.False(gate.ShouldSend(Tone(0.5f), TimeSpan.Zero));
    }

    [Fact]
    public void Nguong_bang_khong_van_chan_duoc_im_lang_tuyet_doi()
    {
        var gate = new EnergyGate(threshold: 0f, Hangover);
        Assert.False(gate.ShouldSend(Silence(), TimeSpan.Zero));
    }

    [Fact]
    public void Trong_hangover_thi_im_lang_van_duoc_gui()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        gate.ShouldSend(Tone(0.9f), TimeSpan.FromSeconds(1));
        // Đuôi từ cuối câu nằm ở đây. Cắt là mất chữ.
        Assert.True(gate.ShouldSend(Silence(), TimeSpan.FromSeconds(1.5)));
    }

    [Fact]
    public void Dung_bien_hangover_van_con_duoc_gui()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        gate.ShouldSend(Tone(0.9f), TimeSpan.FromSeconds(1));
        Assert.True(gate.ShouldSend(Silence(), TimeSpan.FromSeconds(1.6)));
    }

    [Fact]
    public void Qua_hangover_thi_ngung_gui()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        gate.ShouldSend(Tone(0.9f), TimeSpan.FromSeconds(1));
        Assert.False(gate.ShouldSend(Silence(), TimeSpan.FromSeconds(1.7)));
    }

    [Fact]
    public void Tieng_moi_lam_moi_lai_hangover()
    {
        var gate = new EnergyGate(Threshold, Hangover);
        gate.ShouldSend(Tone(0.9f), TimeSpan.FromSeconds(1));
        gate.ShouldSend(Tone(0.9f), TimeSpan.FromSeconds(1.5));
        Assert.True(gate.ShouldSend(Silence(), TimeSpan.FromSeconds(2.0)));
    }

    [Fact]
    public void Chua_tung_co_tieng_thi_khong_gui_du_thoi_gian_troi_bao_lau()
    {
        // Bẫy đã mắc một lần trong spike: mốc "lần cuối có tiếng" khởi tạo bằng
        // TimeSpan.MinValue rồi đem trừ sẽ tràn TimeSpan và ném OverflowException.
        var gate = new EnergyGate(Threshold, Hangover);
        Assert.False(gate.ShouldSend(Silence(), TimeSpan.FromHours(10)));
    }
}
