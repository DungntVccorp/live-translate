using LiveTranslate.Core;
using Xunit;

namespace LiveTranslate.Tests;

public class ReconnectPolicyTests
{
    [Fact]
    public void Het_quota_thi_dung_han_khong_noi_lai()
    {
        // Luật quan trọng nhất của lớp này. Nối lại vòng lặp khi đã hết quota chỉ đốt thêm
        // phần còn lại và làm người dùng mất cả buổi mà không hiểu tại sao.
        var policy = new ReconnectPolicy();
        Assert.False(policy.ShouldRetry("1011 InternalServerError — Resource has been exhausted"));
    }

    [Fact]
    public void Nhan_ra_het_quota_qua_ma_1011()
    {
        Assert.True(ReconnectPolicy.IsFatal("1011 InternalServerError — bat ky"));
    }

    [Fact]
    public void Nhan_ra_het_quota_qua_chu_exhausted_du_ma_khac()
    {
        Assert.True(ReconnectPolicy.IsFatal("1008 PolicyViolation — quota exhausted"));
    }

    [Fact]
    public void Loi_thoang_qua_thi_van_thu_lai()
    {
        var policy = new ReconnectPolicy();
        Assert.True(policy.ShouldRetry("mat mang"));
    }

    [Fact]
    public void Hong_lien_tiep_qua_han_thi_bo_cuoc()
    {
        var policy = new ReconnectPolicy();
        for (var i = 1; i < ReconnectPolicy.MaxConsecutiveFailures; i++)
            Assert.True(policy.ShouldRetry("mat mang"));

        Assert.False(policy.ShouldRetry("mat mang"));
    }

    [Fact]
    public void Mo_duoc_mot_phien_thi_xoa_bo_dem_hong()
    {
        // Cuộc họp một tiếng có thể rớt mạng vài lần rải rác. Chỉ hỏng LIÊN TIẾP mới đáng bỏ cuộc.
        var policy = new ReconnectPolicy();
        for (var i = 1; i < ReconnectPolicy.MaxConsecutiveFailures; i++)
            policy.ShouldRetry("mat mang");

        policy.Reset();

        Assert.Equal(0, policy.ConsecutiveFailures);
        Assert.True(policy.ShouldRetry("mat mang"));
    }

    [Fact]
    public void Ly_do_rong_khong_lam_sap_chinh_sach()
    {
        var policy = new ReconnectPolicy();
        Assert.True(policy.ShouldRetry(""));
        Assert.False(ReconnectPolicy.IsFatal(""));
    }
}
