using NAudio.Wave;

namespace VirtualMicTts.Audio;

public sealed class AudioRouter : IAudioRouter
{
    private readonly IWaveFormatAdapter _adapter;
    private readonly List<IWavePlayer> _active = new();
    private readonly object _gate = new();

    public AudioRouter(IWaveFormatAdapter adapter) => _adapter = adapter;

    public async Task PlayAsync(byte[] pcm, WaveFormat sourceFormat, IAudioOutputDevice primary,
                                IAudioOutputDevice? monitor, float monitorVolume, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var primaryTask = PlayOnAsync(pcm, sourceFormat, primary, 1f, ct);
        var monitorTask = monitor is null
            ? Task.CompletedTask
            : PlayOnSwallowingErrorsAsync(pcm, sourceFormat, monitor, monitorVolume, ct);

        try
        {
            await primaryTask.ConfigureAwait(false);
        }
        finally
        {
            await monitorTask.ConfigureAwait(false);
        }
    }

    public void Stop()
    {
        List<IWavePlayer> snapshot;
        lock (_gate) snapshot = _active.ToList();

        foreach (var player in snapshot)
        {
            try { player.Stop(); }
            catch (Exception) { /* thiết bị có thể đã biến mất; không có gì cứu được ở đây */ }
        }
    }

    private async Task PlayOnSwallowingErrorsAsync(byte[] pcm, WaveFormat sourceFormat,
        IAudioOutputDevice device, float volume, CancellationToken ct)
    {
        try
        {
            await PlayOnAsync(pcm, sourceFormat, device, volume, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Nhánh nghe lại chỉ để người dùng tự nghe. Nó hỏng thì chức năng chính vẫn phải chạy.
        }
    }

    private async Task PlayOnAsync(byte[] pcm, WaveFormat sourceFormat,
        IAudioOutputDevice device, float volume, CancellationToken ct)
    {
        IWaveProvider source = new RawSourceWaveStream(new MemoryStream(pcm, writable: false), sourceFormat);

        if (volume < 0.999f && sourceFormat.BitsPerSample == 16)
            source = new VolumeWaveProvider16(source) { Volume = volume };

        var adapted = _adapter.Adapt(source, device.MixFormat);
        var player = device.CreatePlayer();

        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.PlaybackStopped += (_, args) =>
        {
            if (args.Exception is not null) finished.TrySetException(args.Exception);
            else finished.TrySetResult();
        };

        lock (_gate) _active.Add(player);

        await using var registration = ct.Register(() =>
        {
            try { player.Stop(); }
            catch (Exception) { /* đã dừng rồi */ }
        }).ConfigureAwait(false);

        try
        {
            player.Init(adapted);
            player.Play();
            await finished.Task.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
        finally
        {
            lock (_gate) _active.Remove(player);
            player.Dispose();
        }
    }
}
