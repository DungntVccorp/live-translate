using VirtualMicTts.Tts;
using Xunit;

namespace VirtualMicTts.Tests;

/// <summary>
/// Chạy WinRT thật trên máy thật, cùng kiểu với SapiTtsEngineTests trước đây. Yêu cầu máy có
/// ít nhất một giọng en. Test nào cần giọng vi-VN thì tự bỏ qua khi máy chưa cài gói đó, thay
/// vì làm đỏ cả bộ test trên máy khác.
/// </summary>
public class WinRtTtsEngineTests
{
    private static bool HasVietnamese(ITtsEngine engine) =>
        engine.GetVoices().Any(v => v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void GetVoices_ThayNhieuGiongHonSapi()
    {
        using var engine = new WinRtTtsEngine();

        var voices = engine.GetVoices();

        // Đây là cả lý do tồn tại của engine này: SAPI thấy 12 giọng trên máy đích, WinRT thấy 31.
        Assert.True(voices.Count > 12,
            $"WinRT phải thấy nhiều giọng hơn SAPI, chỉ thấy {voices.Count}");
        Assert.Contains(voices, v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GetVoices_MoiGiongDeuCoTenVaCulture()
    {
        using var engine = new WinRtTtsEngine();

        foreach (var voice in engine.GetVoices())
        {
            Assert.False(string.IsNullOrWhiteSpace(voice.Name));
            Assert.False(string.IsNullOrWhiteSpace(voice.Culture));
        }
    }

    [Fact]
    public void GetVoices_ThayGiongVietNeuDaCaiGoi()
    {
        using var engine = new WinRtTtsEngine();

        if (!HasVietnamese(engine)) return;   // máy chưa cài gói vi-VN

        Assert.Contains(engine.GetVoices(),
            v => v.Name.Contains("An", StringComparison.OrdinalIgnoreCase) &&
                 v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SelectVoice_TenKhongTonTai_FallbackSangGiongEn_KhongNem()
    {
        using var engine = new WinRtTtsEngine();

        engine.SelectVoice("Giong Khong Ton Tai 12345");

        Assert.NotNull(engine.SelectedVoice);
        Assert.StartsWith("en", engine.SelectedVoice!.Culture, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SelectVoice_TenTonTai_ChonDungGiongDo()
    {
        using var engine = new WinRtTtsEngine();
        var target = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(target.Name);

        Assert.Equal(target, engine.SelectedVoice);
    }

    [Fact]
    public async Task SynthesizeAsync_TraVePcm16BitCoDuLieu()
    {
        using var engine = new WinRtTtsEngine();
        engine.SelectVoice(null);

        var audio = await engine.SynthesizeAsync("Hello world, this is a test.", CancellationToken.None);

        Assert.True(audio.Pcm.Length > 0, "PCM phải có dữ liệu");
        Assert.Equal(16, audio.Format.BitsPerSample);
        Assert.True(audio.Format.SampleRate > 0);
        Assert.True(audio.Format.Channels >= 1);
    }

    [Fact]
    public async Task SynthesizeAsync_DocDinhDangTuHeaderChuKhongDoanCung()
    {
        // Spec §3.1: phải đọc header WAV thay vì giả định 16 kHz. Đo thực cho 16000 Hz mono,
        // nhưng test khẳng định định dạng ĐỌC ĐƯỢC và nhất quán, không khẳng định con số cứng.
        using var engine = new WinRtTtsEngine();
        engine.SelectVoice(null);

        var audio = await engine.SynthesizeAsync("Testing the wave header.", CancellationToken.None);

        var bytesPerSample = audio.Format.BitsPerSample / 8 * audio.Format.Channels;
        Assert.True(audio.Pcm.Length % bytesPerSample == 0,
            "độ dài PCM phải là bội số của kích thước một frame — nếu không thì header đọc sai");
    }

    [Fact]
    public async Task SynthesizeAsync_GiongViet_DocDuocVanBanLanVietAnh()
    {
        using var engine = new WinRtTtsEngine();
        if (!HasVietnamese(engine)) return;

        var vi = engine.GetVoices()
            .First(v => v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
        engine.SelectVoice(vi.Name);

        var audio = await engine.SynthesizeAsync(
            "Tôi cần deploy cái service này lên production.", CancellationToken.None);

        Assert.True(audio.Pcm.Length > 0);
        Assert.Equal(vi, engine.SelectedVoice);
    }

    [Fact]
    public async Task SynthesizeAsync_TokenDaHuy_NemOperationCanceled()
    {
        using var engine = new WinRtTtsEngine();
        engine.SelectVoice(null);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => engine.SynthesizeAsync("Hello", cts.Token));
    }

    [Fact]
    public async Task SynthesizeAsync_GoiNhieuLanLienTiep_KhongLoi()
    {
        using var engine = new WinRtTtsEngine();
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
        using var engine = new WinRtTtsEngine();
        engine.SelectVoice(null);
        const string text = "This is a reasonably long sentence used to compare speaking rates.";

        engine.SetRate(0);
        var normal = await engine.SynthesizeAsync(text, CancellationToken.None);

        engine.SetRate(8);
        var fast = await engine.SynthesizeAsync(text, CancellationToken.None);

        Assert.True(fast.Pcm.Length < normal.Pcm.Length,
            $"rate=8 cho {fast.Pcm.Length} byte, không ít hơn rate=0 cho {normal.Pcm.Length} byte");
    }

    [Fact]
    public async Task SynthesizeAsync_SauKhiDispose_NemObjectDisposed()
    {
        var engine = new WinRtTtsEngine();
        engine.SelectVoice(null);
        engine.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => engine.SynthesizeAsync("Hello", CancellationToken.None));
    }

    // ---- Tự chọn giọng theo ngôn ngữ -------------------------------------

    private const string NoVoice = "";

    [Fact]
    public async Task AutoVoice_VanBanViet_ChonGiongViet()
    {
        using var engine = new WinRtTtsEngine();
        if (!HasVietnamese(engine)) return;

        var vi = engine.GetVoices()
            .First(v => v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
        var en = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(true, vi.Name, en.Name, 0.05);

        await engine.SynthesizeAsync("Tôi cần đọc đoạn văn bản này.", CancellationToken.None);

        Assert.Equal(vi.Name, engine.LastUsedVoiceName);
    }

    [Fact]
    public async Task AutoVoice_VanBanAnh_ChonGiongAnh()
    {
        using var engine = new WinRtTtsEngine();
        if (!HasVietnamese(engine)) return;

        var vi = engine.GetVoices()
            .First(v => v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
        var en = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(vi.Name);
        engine.ConfigureAutoVoice(true, vi.Name, en.Name, 0.05);

        await engine.SynthesizeAsync("Please read this sentence aloud.", CancellationToken.None);

        Assert.Equal(en.Name, engine.LastUsedVoiceName);
    }

    [Fact]
    public async Task AutoVoice_Tat_LuonDungGiongDaChonTay()
    {
        using var engine = new WinRtTtsEngine();
        var voices = engine.GetVoices();
        var en = voices.First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        // Giọng khác hẳn để chứng minh cờ tắt thực sự thắng, chứ không phải hai đường cùng
        // dẫn về một kết quả rồi test pass vì trùng hợp.
        var other = voices.First(v => v.Name != en.Name);

        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(false, other.Name, other.Name, 0.05);

        await engine.SynthesizeAsync("Tôi cần đọc đoạn văn bản này.", CancellationToken.None);

        Assert.Equal(en.Name, engine.LastUsedVoiceName);
    }

    [Fact]
    public async Task AutoVoice_GiongCauHinhKhongTonTai_LuiVeGiongDaChon_KhongNem()
    {
        using var engine = new WinRtTtsEngine();
        var en = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(true, "Giong Khong Ton Tai 12345", en.Name, 0.05);

        // Không được ném: người dùng chưa cài gói vi-VN vẫn phải đọc được, chỉ là bằng giọng lùi.
        var audio = await engine.SynthesizeAsync("Tôi cần đọc.", CancellationToken.None);

        Assert.True(audio.Pcm.Length > 0);
        Assert.Equal(en.Name, engine.LastUsedVoiceName);
    }

    [Fact]
    public async Task AutoVoice_ChuaCauHinhGiongNao_LuiVeGiongDaChon()
    {
        using var engine = new WinRtTtsEngine();
        var en = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(true, NoVoice, NoVoice, 0.05);

        await engine.SynthesizeAsync("Tôi cần đọc đoạn văn bản này.", CancellationToken.None);

        Assert.Equal(en.Name, engine.LastUsedVoiceName);
    }

    [Fact]
    public async Task AutoVoice_KhongDoiSelectedVoice()
    {
        // SelectedVoice giữ nghĩa "giọng đã cấu hình/chọn tay". Program.cs dùng nó cho cảnh báo
        // lúc khởi động và TrayApp dùng cho dấu tick — nếu tự chọn giọng làm nó nhảy theo từng
        // câu thì cả hai chỗ đó nói sai.
        using var engine = new WinRtTtsEngine();
        if (!HasVietnamese(engine)) return;

        var vi = engine.GetVoices()
            .First(v => v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
        var en = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(true, vi.Name, en.Name, 0.05);

        await engine.SynthesizeAsync("Tôi cần đọc đoạn văn bản này.", CancellationToken.None);

        Assert.Equal(en.Name, engine.SelectedVoice!.Name);
    }

    [Fact]
    public async Task AutoVoice_TatSauKhiBat_KhongConSotGiongTuChonCu()
    {
        // Bug review: tắt "tự chọn giọng" sau khi nó vừa tự chuyển sang giọng Việt phải trả về
        // đúng giọng đã chọn tay. Bản lỗi return sớm ở nhánh !_autoVoice, bỏ qua khối phục hồi,
        // nên _synth.Voice còn sót lại giọng Việt của lần đọc tự chọn trước đó. Dùng ĐỘ DÀI PCM
        // làm bằng chứng khách quan giọng nào thực sự đọc — không dùng LastUsedVoiceName, vì đó
        // là đúng cái field mà bug làm cho nói dối.
        using var engine = new WinRtTtsEngine();
        if (!HasVietnamese(engine)) return;

        var vi = engine.GetVoices()
            .First(v => v.Culture.StartsWith("vi", StringComparison.OrdinalIgnoreCase));
        var en = engine.GetVoices()
            .First(v => v.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        const string englishSentence = "This is a fixed English sentence used only to measure PCM length.";

        // 1. Tham chiếu: câu tiếng Anh cố định đọc bằng giọng Anh, tự chọn tắt.
        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(false, vi.Name, en.Name, 0.05);
        var enReference = await engine.SynthesizeAsync(englishSentence, CancellationToken.None);

        // 2. Tham chiếu: CÙNG câu đó đọc bằng giọng Việt, tự chọn tắt.
        engine.SelectVoice(vi.Name);
        engine.ConfigureAutoVoice(false, vi.Name, en.Name, 0.05);
        var viReference = await engine.SynthesizeAsync(englishSentence, CancellationToken.None);

        if (enReference.Pcm.Length == viReference.Pcm.Length) return; // proxy không phân biệt được trên máy này

        // 3. Chọn giọng Anh tay, bật tự chọn, đọc câu Việt (tự chọn chuyển sang giọng Việt),
        //    rồi TẮT tự chọn và đọc lại câu tiếng Anh cố định.
        engine.SelectVoice(en.Name);
        engine.ConfigureAutoVoice(true, vi.Name, en.Name, 0.05);
        await engine.SynthesizeAsync("Tôi cần đọc đoạn văn bản này.", CancellationToken.None);
        engine.ConfigureAutoVoice(false, vi.Name, en.Name, 0.05);
        var afterAutoOff = await engine.SynthesizeAsync(englishSentence, CancellationToken.None);

        // Trước khi sửa: bằng viReference.Pcm.Length (giọng Việt tự chọn còn sót lại).
        Assert.Equal(enReference.Pcm.Length, afterAutoOff.Pcm.Length);
    }
}
