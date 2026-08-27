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
        // Tách chuỗi dispose ra biến riêng thay vì một biểu thức duy nhất: phải dispose
        // MemoryStream, RawSourceWaveStream, và resampler (nếu adapter tạo mới). Production
        // luôn cần resample vì engine ra 16 kHz mono còn CABLE Input chạy 48 kHz stereo float, nên
        // đường này chạy mỗi lần bấm hotkey — rò rỉ tích lũy. VolumeWaveProvider16 không
        // implement IDisposable trong NAudio nên không cần dispose.
        var ms = new MemoryStream(pcm, writable: false);
        var raw = new RawSourceWaveStream(ms, sourceFormat);
        IWaveProvider current = raw;

        if (volume < 0.999f && sourceFormat.BitsPerSample == 16)
        {
            // VolumeWaveProvider16 không implement IDisposable (NAudio thiết kế vậy — nó chỉ
            // giữ tham chiếu tới provider bên trong); chỉ cần tạo wrapper, không dispose.
            current = new VolumeWaveProvider16(current) { Volume = volume };
        }

        var adapted = _adapter.Adapt(current, device.MixFormat);
        // Adapter trả về cùng tham chiếu khi định dạng khớp, và một wrapper mới (MediaFoundationResampler)
        // khi không khớp. Chỉ dispose wrapper mới — nếu không sẽ double-dispose và ném.
        var adapterCreatedWrapper = !ReferenceEquals(adapted, current);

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
            // Thứ tự: ngoài vào trong. RawSourceWaveStream.Dispose giải phóng MemoryStream bên
            // trong nó, nên không dispose ms trước raw. Adapter wrapper (nếu adapter tạo mới)
            // không tự dispose đầu vào, nên phải dispose tay. VolumeWaveProvider16 không
            // IDisposable nên bỏ qua.
            if (adapterCreatedWrapper && adapted is IDisposable adapterWrapper) adapterWrapper.Dispose();
            raw.Dispose();
        }
    }
}
