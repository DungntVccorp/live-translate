using VirtualMicTts.Tts;
using Xunit;

namespace VirtualMicTts.Tests;

/// <summary>Chạy SAPI thật. Yêu cầu máy có ít nhất một giọng en-US.</summary>
public class SapiTtsEngineTests
{
    [Fact]
    public void GetVoices_TraVeItNhatMotGiongEnUs()
    {
        using var engine = new SapiTtsEngine();

        var voices = engine.GetVoices();

        Assert.NotEmpty(voices);
        Assert.Contains(voices, v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SelectVoice_TenKhongTonTai_FallbackSangGiongEn_KhongNemException()
    {
        using var engine = new SapiTtsEngine();

        engine.SelectVoice("Giong Khong Ton Tai 12345");

        Assert.NotNull(engine.SelectedVoice);
        Assert.StartsWith("en", engine.SelectedVoice!.Culture, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SelectVoice_TenTonTai_ChonDungGiongDo()
    {
        using var engine = new SapiTtsEngine();
        var target = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(target.Name);

        Assert.Equal(target, engine.SelectedVoice);
    }

    [Fact]
    public async Task SynthesizeAsync_TraVePcm16BitCoDuLieu()
    {
        using var engine = new SapiTtsEngine();
        engine.SelectVoice(null);

        var audio = await engine.SynthesizeAsync("Hello world, this is a test.", CancellationToken.None);

        Assert.True(audio.Pcm.Length > 0, "PCM phải có dữ liệu");
        Assert.Equal(16, audio.Format.BitsPerSample);
        Assert.True(audio.Format.SampleRate > 0);
        Assert.True(audio.Format.Channels >= 1);
    }

    [Fact]
    public async Task SynthesizeAsync_TokenDaHuy_NemOperationCanceled()
    {
        using var engine = new SapiTtsEngine();
        engine.SelectVoice(null);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => engine.SynthesizeAsync("Hello", cts.Token));
    }

    [Fact]
    public async Task SynthesizeAsync_GoiNhieuLanLienTiep_KhongLoi()
    {
        using var engine = new SapiTtsEngine();
        engine.SelectVoice(null);

        var a = await engine.SynthesizeAsync("First sentence.", CancellationToken.None);
        var b = await engine.SynthesizeAsync("Second sentence is longer than the first one.",
                                             CancellationToken.None);

        Assert.True(a.Pcm.Length > 0);
        Assert.True(b.Pcm.Length > a.Pcm.Length);
    }

    [Fact]
    public async Task SetRate_TocDoNhanhHon_ChoRaItDuLieuHon()
    {
        using var engine = new SapiTtsEngine();
        engine.SelectVoice(null);
        const string text = "This is a reasonably long sentence used to compare speaking rates.";

        engine.SetRate(0);
        var normal = await engine.SynthesizeAsync(text, CancellationToken.None);

        engine.SetRate(8);
        var fast = await engine.SynthesizeAsync(text, CancellationToken.None);

        Assert.True(fast.Pcm.Length < normal.Pcm.Length);
    }
}
