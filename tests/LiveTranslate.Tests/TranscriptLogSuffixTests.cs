using LiveTranslate;
using Xunit;

namespace LiveTranslate.Tests;

public class TranscriptLogSuffixTests
{
    [Fact]
    public void Ten_file_co_hau_to_chieu()
    {
        var at = new DateTime(2026, 10, 12, 9, 30, 0, DateTimeKind.Local);
        Assert.Equal("2026-10-12_093000_nghe.log", TranscriptLog.FileNameFor(at, "nghe"));
    }

    [Fact]
    public void Hai_chieu_bat_cung_giay_ra_hai_file_khac_nhau()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = new DateTime(2026, 10, 12, 9, 30, 0);
            using var nghe = TranscriptLog.Create(dir, now, "nghe");
            using var noi = TranscriptLog.Create(dir, now, "noi");

            Assert.NotEqual(nghe.Path, noi.Path);
            Assert.EndsWith("_noi.log", noi.Path);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
