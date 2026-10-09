using System.Text.Json;
using LiveTranslate.Core;
using Xunit;

namespace LiveTranslate.Tests;

public class LiveMessagesTests
{
    private static JsonElement SetupBody(string? handle = null, string model = "models/gemini-3.5-live-translate-preview")
    {
        var doc = JsonDocument.Parse(LiveMessages.Setup(model, "vi", echoTargetLanguage: true, handle));
        return doc.RootElement.GetProperty("setup").Clone();
    }

    // ---------- dựng setup ----------

    [Fact]
    public void Setup_dung_ten_model_da_do_duoc()
    {
        Assert.Equal(LiveMessages.DefaultModel, SetupBody().GetProperty("model").GetString());
    }

    [Fact]
    public void Setup_goi_ten_model_nguoi_dung_da_chon()
    {
        // Google đổi tên bản preview là chuyện chắc chắn xảy ra; khi đó chỉ sửa settings.json,
        // không build lại. Hàm này phải lấy đúng tên được đưa vào, không tự đặt lại.
        Assert.Equal("models/le-model-moi",
                     SetupBody(model: "models/le-model-moi").GetProperty("model").GetString());
    }

    [Fact]
    public void Hai_truong_transcription_nam_o_cap_setup_KHONG_trong_generationConfig()
    {
        // Test này khoá kiến thức mua bằng lỗi server 1007. Tài liệu Google nói ngược lại.
        // Nếu ai đó "sửa cho đúng doc", test này đỏ trước khi app chết ngoài đời.
        var setup = SetupBody();

        Assert.True(setup.TryGetProperty("inputAudioTranscription", out _));
        Assert.True(setup.TryGetProperty("outputAudioTranscription", out _));

        var gen = setup.GetProperty("generationConfig");
        Assert.False(gen.TryGetProperty("inputAudioTranscription", out _));
        Assert.False(gen.TryGetProperty("outputAudioTranscription", out _));
    }

    [Fact]
    public void Setup_chi_xin_mot_phuong_thuc_tra_ve_la_AUDIO()
    {
        var modalities = SetupBody().GetProperty("generationConfig").GetProperty("responseModalities");
        Assert.Equal(1, modalities.GetArrayLength());
        Assert.Equal("AUDIO", modalities[0].GetString());
    }

    [Fact]
    public void Setup_mang_dung_cau_hinh_dich()
    {
        var cfg = SetupBody().GetProperty("generationConfig").GetProperty("translationConfig");
        Assert.Equal("vi", cfg.GetProperty("targetLanguageCode").GetString());
        Assert.True(cfg.GetProperty("echoTargetLanguage").GetBoolean());
    }

    [Fact]
    public void Khong_co_handle_thi_khong_gan_sessionResumption()
    {
        // Hình dạng setup KHÔNG có trường này đã được server chấp nhận. Đừng đụng vào nó
        // khi chưa cần.
        Assert.False(SetupBody().TryGetProperty("sessionResumption", out _));
    }

    [Fact]
    public void Chuoi_rong_cung_tinh_la_khong_co_handle()
    {
        Assert.False(SetupBody(handle: "").TryGetProperty("sessionResumption", out _));
    }

    [Fact]
    public void Co_handle_thi_gan_vao_sessionResumption()
    {
        var setup = SetupBody(handle: "abc123");
        Assert.Equal("abc123", setup.GetProperty("sessionResumption").GetProperty("handle").GetString());
    }

    // ---------- dựng chunk audio ----------

    [Fact]
    public void AudioChunk_mang_dung_mimeType_va_du_lieu()
    {
        var pcm = new byte[] { 1, 2, 3, 4 };
        using var doc = JsonDocument.Parse(LiveMessages.AudioChunk(pcm, pcm.Length));
        var audio = doc.RootElement.GetProperty("realtimeInput").GetProperty("audio");

        Assert.Equal("audio/pcm;rate=16000", audio.GetProperty("mimeType").GetString());
        Assert.Equal(pcm, Convert.FromBase64String(audio.GetProperty("data").GetString()!));
    }

    [Fact]
    public void AudioChunk_chi_gui_dung_so_byte_duoc_yeu_cau()
    {
        // Buffer luôn dài 3200 nhưng lần đọc cuối có thể ngắn hơn. Gửi thừa là gửi rác.
        var pcm = new byte[] { 1, 2, 3, 4, 9, 9, 9, 9 };
        using var doc = JsonDocument.Parse(LiveMessages.AudioChunk(pcm, 4));
        var data = doc.RootElement.GetProperty("realtimeInput").GetProperty("audio")
                      .GetProperty("data").GetString()!;

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, Convert.FromBase64String(data));
    }

    [Fact]
    public void AudioChunk_khong_escape_dau_cong_trong_base64()
    {
        // { 0xFB, 0xFF } cho base64 "+/8=". Encoder mặc định biến '+' thành +,
        // phồng payload vô ích trên một đường gửi chạy suốt cuộc họp.
        var json = LiveMessages.AudioChunk(new byte[] { 0xFB, 0xFF }, 2);

        Assert.DoesNotContain("\\u002B", json);
        Assert.Contains("+/8=", json);
    }

    // ---------- đọc frame từ server ----------

    [Fact]
    public void Parse_doc_duoc_setupComplete()
    {
        Assert.True(LiveMessages.Parse("""{"setupComplete":{}}""").SetupComplete);
    }

    [Fact]
    public void Parse_doc_duoc_goAway_kem_timeLeft()
    {
        // Đo được: timeLeft luôn về dưới dạng CHUỖI "50s", không phải số.
        //
        // JSON dưới đây được DỰNG LẠI theo hình dạng đã quan sát, không phải frame thô bắt
        // được: spike ghi log ở mức thông điệp chứ không lưu frame. Xem spec §8.
        var ev = LiveMessages.Parse("""{"goAway":{"timeLeft":"50s"}}""");
        Assert.Equal("50s", ev.GoAwayTimeLeft);
    }

    [Fact]
    public void Parse_doc_duoc_goAway_khong_kem_timeLeft()
    {
        // Vẫn phải nhận ra là có goAway, vì đó mới là tín hiệu cần hành động.
        //
        // Cũng là JSON DỰNG LẠI chứ không phải frame bắt được — xem spec §8.
        var ev = LiveMessages.Parse("""{"goAway":{}}""");
        Assert.NotNull(ev.GoAwayTimeLeft);
    }

    [Fact]
    public void Parse_doc_duoc_handle_noi_lai()
    {
        var ev = LiveMessages.Parse("""{"sessionResumptionUpdate":{"newHandle":"h-42"}}""");
        Assert.Equal("h-42", ev.ResumptionHandle);
    }

    [Fact]
    public void Handle_rong_thi_coi_nhu_khong_co()
    {
        // Nối lại bằng handle rỗng sẽ bị server từ chối; thà coi như chưa có còn hơn.
        var ev = LiveMessages.Parse("""{"sessionResumptionUpdate":{"newHandle":""}}""");
        Assert.Null(ev.ResumptionHandle);
    }

    [Fact]
    public void Parse_doc_duoc_transcript_hai_chieu()
    {
        var ev = LiveMessages.Parse("""
            {"serverContent":{
              "inputTranscription":{"text":"heavy load,","languageCode":"en"},
              "outputTranscription":{"text":"khi tải nặng,"}}}
            """);

        Assert.Equal("heavy load,", ev.InputTranscript);
        Assert.Equal("en", ev.InputLanguage);
        Assert.Equal("khi tải nặng,", ev.OutputTranscript);
    }

    [Fact]
    public void Parse_doc_duoc_audio_tu_modelTurn()
    {
        var ev = LiveMessages.Parse("""
            {"serverContent":{"modelTurn":{"parts":[{"inlineData":{"data":"AQID"}}]}}}
            """);

        Assert.Equal(new byte[] { 1, 2, 3 }, ev.Audio);
    }

    [Fact]
    public void Nhieu_part_thi_noi_audio_lai_theo_dung_thu_tu()
    {
        var ev = LiveMessages.Parse("""
            {"serverContent":{"modelTurn":{"parts":[
              {"inlineData":{"data":"AQID"}},
              {"inlineData":{"data":"BAUG"}}]}}}
            """);

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, ev.Audio);
    }

    [Fact]
    public void Part_khong_co_inlineData_thi_bo_qua_chu_khong_nem()
    {
        var ev = LiveMessages.Parse("""
            {"serverContent":{"modelTurn":{"parts":[{"text":"xin chào"}]}}}
            """);

        Assert.Null(ev.Audio);
    }

    [Fact]
    public void Frame_khong_hieu_thi_tra_ve_su_kien_rong()
    {
        var ev = LiveMessages.Parse("""{"somethingNew":{"x":1}}""");

        Assert.False(ev.SetupComplete);
        Assert.Null(ev.Audio);
        Assert.Null(ev.InputTranscript);
        Assert.Null(ev.OutputTranscript);
        Assert.Null(ev.ResumptionHandle);
        Assert.Null(ev.GoAwayTimeLeft);
    }

    [Fact]
    public void JSON_hong_thi_nem_JsonException()
    {
        // Lớp thuần nói thật về dữ liệu hỏng. LiveSession mới là chỗ quyết định rằng
        // một frame hỏng không được giết cả phiên họp.
        //
        // ThrowsAny chứ không phải Throws: JsonDocument.Parse thực sự ném
        // System.Text.Json.JsonReaderException (lớp con nội bộ của JsonException), và
        // Assert.Throws<T> của xUnit đòi khớp kiểu tuyệt đối nên sẽ đỏ sai chỗ. Ý định của
        // test không đổi: một JsonException (hoặc lớp con) phải thoát ra ngoài, không bị nuốt.
        Assert.ThrowsAny<JsonException>(() => LiveMessages.Parse("{khong phai json"));
    }
}
