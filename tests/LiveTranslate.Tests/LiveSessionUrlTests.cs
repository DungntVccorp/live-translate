using LiveTranslate.Net;
using Xunit;

namespace LiveTranslate.Tests;

public class LiveSessionUrlTests
{
    [Fact]
    public void Dung_dung_endpoint_BidiGenerateContent_cua_v1beta()
    {
        Assert.StartsWith(
            "wss://generativelanguage.googleapis.com/ws/"
            + "google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent",
            LiveSession.BuildUrl("k"));
    }

    [Fact]
    public void Key_dang_AIza_di_qua_tham_so_key()
    {
        Assert.Contains("?key=AIzaABC", LiveSession.BuildUrl("AIzaABC"));
    }

    [Fact]
    public void Key_dang_AQ_cung_di_qua_tham_so_key()
    {
        // AI Studio phát cả hai dạng. Đoán dạng key theo tiền tố rồi đẩy dạng này vào
        // ?access_token= sẽ ăn 1008 "unregistered caller" — đã mất một buổi vì đúng chỗ này.
        Assert.Contains("?key=AQ.ABC", LiveSession.BuildUrl("AQ.ABC"));
    }

    [Fact]
    public void Khong_bao_gio_dung_access_token()
    {
        Assert.DoesNotContain("access_token", LiveSession.BuildUrl("AQ.ABC"));
    }

    [Fact]
    public void Key_co_ky_tu_dac_biet_duoc_escape()
    {
        Assert.Contains("a%2Bb", LiveSession.BuildUrl("a+b"));
    }
}
