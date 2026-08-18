using NAudio.Wave;
using VirtualMicTts.Audio;
using Xunit;

namespace VirtualMicTts.Tests;

/// <summary>Chạy Media Foundation thật.</summary>
public class WaveFormatAdapterTests
{
    [Fact]
    public void Adapt_16kHzMono_Sang44kHzStereo_DoiDungDinhDang()
    {
        var adapter = new MediaFoundationWaveFormatAdapter();
        var source = new RawSourceWaveStream(new MemoryStream(new byte[16000 * 2]),
                                             new WaveFormat(16000, 16, 1));
        var target = new WaveFormat(44100, 16, 2);

        var adapted = adapter.Adapt(source, target);

        Assert.Equal(44100, adapted.WaveFormat.SampleRate);
        Assert.Equal(2, adapted.WaveFormat.Channels);

        var buffer = new byte[8192];
        var read = adapted.Read(buffer, 0, buffer.Length);
        Assert.True(read > 0, "resampler phải trả về dữ liệu");
    }

    [Fact]
    public void Adapt_DinhDangDaKhop_TraVeChinhNguon()
    {
        var adapter = new MediaFoundationWaveFormatAdapter();
        var format = new WaveFormat(44100, 16, 2);
        var source = new RawSourceWaveStream(new MemoryStream(new byte[4096]), format);

        var adapted = adapter.Adapt(source, format);

        Assert.Same(source, adapted);
    }
}
