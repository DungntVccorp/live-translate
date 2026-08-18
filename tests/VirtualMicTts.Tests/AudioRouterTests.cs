using NAudio.Wave;
using VirtualMicTts.Audio;
using VirtualMicTts.Tests.Fakes;
using Xunit;

namespace VirtualMicTts.Tests;

public class AudioRouterTests
{
    private static readonly WaveFormat SapiFormat = new(16000, 16, 1);

    private static byte[] Pcm(int bytes) => new byte[bytes];

    [Fact]
    public async Task PlayAsync_KhongCoMonitor_ChiPhatTrenThietBiChinh()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input");
        var router = new AudioRouter(adapter);

        await router.PlayAsync(Pcm(3200), SapiFormat, primary, null, 0.6f, CancellationToken.None);

        Assert.Single(primary.Players);
        Assert.True(primary.Players[0].InitCalled);
        Assert.True(primary.Players[0].PlayCalled);
        Assert.True(primary.Players[0].DisposeCalled);
    }

    [Fact]
    public async Task PlayAsync_CoMonitor_PhatTrenCaHaiThietBi()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input");
        var monitor = new FakeAudioOutputDevice("Headphones");
        var router = new AudioRouter(adapter);

        await router.PlayAsync(Pcm(3200), SapiFormat, primary, monitor, 0.6f, CancellationToken.None);

        Assert.True(primary.Players[0].PlayCalled);
        Assert.True(monitor.Players[0].PlayCalled);
    }

    [Fact]
    public async Task PlayAsync_ResampleVeMixFormatCuaTungThietBi()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input", new WaveFormat(44100, 16, 2));
        var monitor = new FakeAudioOutputDevice("Headphones", new WaveFormat(48000, 16, 2));
        var router = new AudioRouter(adapter);

        await router.PlayAsync(Pcm(3200), SapiFormat, primary, monitor, 0.6f, CancellationToken.None);

        Assert.Contains(adapter.RequestedTargets, f => f.SampleRate == 44100);
        Assert.Contains(adapter.RequestedTargets, f => f.SampleRate == 48000);
    }

    [Fact]
    public async Task PlayAsync_MonitorLoi_ThietBiChinhVanPhatXong()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input");
        var monitor = new FakeAudioOutputDevice("Headphones",
            throwOnInit: new InvalidOperationException("thiet bi bien mat"));
        var router = new AudioRouter(adapter);

        await router.PlayAsync(Pcm(3200), SapiFormat, primary, monitor, 0.6f, CancellationToken.None);

        Assert.True(primary.Players[0].PlayCalled);
    }

    [Fact]
    public async Task PlayAsync_ThietBiChinhLoi_NemException()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input",
            throwOnInit: new InvalidOperationException("khong khoi tao duoc"));
        var router = new AudioRouter(adapter);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            router.PlayAsync(Pcm(3200), SapiFormat, primary, null, 0.6f, CancellationToken.None));
    }

    [Fact]
    public async Task PlayAsync_TokenDaHuy_NemOperationCanceled()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input");
        var router = new AudioRouter(adapter);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            router.PlayAsync(Pcm(3200), SapiFormat, primary, null, 0.6f, cts.Token));
    }

    [Fact]
    public async Task PlayAsync_LuonDisposePlayerSauKhiXong()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        var primary = new FakeAudioOutputDevice("CABLE Input");
        var monitor = new FakeAudioOutputDevice("Headphones");
        var router = new AudioRouter(adapter);

        await router.PlayAsync(Pcm(3200), SapiFormat, primary, monitor, 0.6f, CancellationToken.None);

        Assert.True(primary.Players[0].DisposeCalled);
        Assert.True(monitor.Players[0].DisposeCalled);
    }

    [Fact]
    public void Stop_KhongCoGiDangPhat_KhongNemException()
    {
        var router = new AudioRouter(new PassThroughWaveFormatAdapter());

        router.Stop();
    }

    [Fact]
    public async Task PlayAsync_HuyGiuaChung_DungPlayerThatVaNemOperationCanceled()
    {
        var adapter = new PassThroughWaveFormatAdapter();
        // autoCompleteOnPlay: false -> Play() không tự bắn PlaybackStopped, mô phỏng thiết bị
        // đang phát dở, để bài test có cơ hội huỷ token TRONG LÚC đang phát (không phải trước đó).
        var primary = new FakeAudioOutputDevice("CABLE Input", autoCompleteOnPlay: false);
        var router = new AudioRouter(adapter);
        using var cts = new CancellationTokenSource();

        var playTask = router.PlayAsync(Pcm(3200), SapiFormat, primary, null, 0.6f, cts.Token);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (primary.Players.Count == 0 || !primary.Players[0].PlayCalled)
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail("Hết thời gian chờ player báo PlayCalled.");
            await Task.Delay(10);
        }

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => playTask);

        Assert.True(primary.Players[0].StopCalled);
        Assert.True(primary.Players[0].DisposeCalled);
        Assert.False(primary.DisposeCalled);
    }
}
