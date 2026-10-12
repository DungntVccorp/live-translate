using LiveTranslate.Core;
using Xunit;

namespace LiveTranslate.Tests;

public class WirePacerTests
{
    private const int Chunk = 3200;   // 100ms @ 16kHz mono 16-bit

    [Fact]
    public void Luc_bat_dau_chua_duoc_san_xuat_gi()
    {
        var pacer = new WirePacer();
        Assert.False(pacer.MayProduce(TimeSpan.Zero));
    }

    [Fact]
    public void Sau_100ms_duoc_san_xuat_dung_mot_chunk()
    {
        var pacer = new WirePacer();
        Assert.True(pacer.MayProduce(TimeSpan.FromMilliseconds(100)));
        pacer.Produced(Chunk);
        Assert.False(pacer.MayProduce(TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public void Thoi_gian_troi_tiep_thi_lai_duoc_san_xuat()
    {
        var pacer = new WirePacer();
        pacer.Produced(Chunk);
        Assert.False(pacer.MayProduce(TimeSpan.FromMilliseconds(100)));
        Assert.True(pacer.MayProduce(TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public void Khong_cho_chay_nhanh_hon_real_time_du_goi_lien_tuc()
    {
        // Đây chính là kịch bản đã đốt quota: vòng lặp gọi liên tục, không ai chặn.
        var pacer = new WirePacer();
        var now = TimeSpan.FromSeconds(1);
        var sent = 0;
        while (pacer.MayProduce(now) && sent < 1000)
        {
            pacer.Produced(Chunk);
            sent++;
        }
        // 1 giây audio = 32000 byte = đúng 10 chunk. Không hơn một cái nào.
        Assert.Equal(10, sent);
    }

    [Fact]
    public void San_xuat_het_ngan_sach_roi_thi_phai_cho_dong_ho_duoi_kip()
    {
        var pacer = new WirePacer();
        pacer.Produced(WirePacer.BytesPerSecond);   // đã gửi đủ 1 giây audio

        // Đúng mốc 1 giây: ngân sách vừa tiêu hết sạch, không còn gì để gửi.
        Assert.False(pacer.MayProduce(TimeSpan.FromSeconds(1)));

        // Đồng hồ nhích 50ms là ngân sách mở lại ngay, dù 50ms chỉ đáng 1600 byte — chưa đầy
        // một chunk. Đó là CÓ Ý: bộ đếm này tính theo byte chứ không theo chunk, vì engine gọi
        // Produced(n) với số byte thật đọc được, không phải với một kích thước cố định.
        Assert.True(pacer.MayProduce(TimeSpan.FromMilliseconds(1050)));
    }

    [Fact]
    public void San_xuat_vuot_ngan_sach_khong_lam_hong_phep_tinh()
    {
        // Không có đường nào trong app làm điều này, nhưng nếu có thì bộ đếm phải khoá cho tới
        // khi đồng hồ đuổi kịp, chứ không được lật dấu rồi mở cổng bừa.
        var pacer = new WirePacer();
        pacer.Produced(WirePacer.BytesPerSecond * 5);   // 5 giây audio ở thời điểm 1 giây

        Assert.False(pacer.MayProduce(TimeSpan.FromSeconds(1)));
        Assert.False(pacer.MayProduce(TimeSpan.FromSeconds(5)));
        Assert.True(pacer.MayProduce(TimeSpan.FromSeconds(6)));
    }

    [Fact]
    public void Ho_dai_thi_chi_duoc_bu_toi_da_hai_giay()
    {
        // Tín dụng tích luỹ phải có trần. Không có trần thì sau một khoảng hở dài — mạng treo,
        // xoay phiên chậm — việc đầu tiên phiên mới làm là đẩy cả phần tồn đọng lên dây trong
        // một hơi, đúng cách đã ăn 1011 Resource exhausted ở spike.
        var pacer = new WirePacer();

        // Mười giây trôi qua mà không sản xuất gì, rồi đẩy hết phần được phép ở mốc đó.
        var mocMuoiGiay = TimeSpan.FromSeconds(10);
        var daDay = 0;
        while (pacer.MayProduce(mocMuoiGiay))
        {
            pacer.Produced(Chunk);
            daDay += Chunk;
        }

        // Hai giây, không phải mười.
        Assert.Equal(2 * WirePacer.BytesPerSecond, daDay);
    }

    [Fact]
    public void Ngan_sach_dung_32000_byte_moi_giay()
    {
        // Khoá hằng số: 16000 Hz × 2 byte. Sai chỗ này là sai toàn bộ chi phí.
        Assert.Equal(32000, WirePacer.BytesPerSecond);
    }
}
