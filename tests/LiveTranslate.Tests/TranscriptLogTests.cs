using LiveTranslate;
using Xunit;

namespace LiveTranslate.Tests;

public class TranscriptLogTests
{
    [Fact]
    public void Ten_file_theo_thoi_diem_mo_phien()
    {
        var at = new DateTime(2026, 9, 11, 15, 34, 52, DateTimeKind.Local);
        Assert.Equal("2026-09-11_153452.log", TranscriptLog.FileNameFor(at));
    }

    [Fact]
    public void Ten_file_dem_du_chu_so()
    {
        var at = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local);
        Assert.Equal("2026-01-02_030405.log", TranscriptLog.FileNameFor(at));
    }

    [Fact]
    public void Ghi_duoc_va_doc_lai_duoc()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path;
            using (var log = TranscriptLog.Create(dir, new DateTime(2026, 9, 11, 1, 2, 3)))
            {
                path = log.Path;
                log.Line("dòng có dấu tiếng Việt");
            }

            Assert.Contains("dòng có dấu tiếng Việt", File.ReadAllText(path));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
