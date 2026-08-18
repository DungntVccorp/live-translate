using NAudio.Wave;
using VirtualMicTts.Audio;

namespace VirtualMicTts.Tests.Fakes;

/// <summary>Player giả: Play() báo phát xong ngay, hoặc ném lỗi nếu được yêu cầu.</summary>
public sealed class FakeWavePlayer : IWavePlayer
{
    private readonly Exception? _throwOnInit;

    public FakeWavePlayer(Exception? throwOnInit = null) => _throwOnInit = throwOnInit;

    public bool InitCalled { get; private set; }
    public bool PlayCalled { get; private set; }
    public bool StopCalled { get; private set; }
    public bool DisposeCalled { get; private set; }
    public WaveFormat? InitFormat { get; private set; }

    public PlaybackState PlaybackState { get; private set; } = PlaybackState.Stopped;
    public float Volume { get; set; } = 1f;

    // NAudio.Core 2.2.1 yêu cầu OutputWaveFormat trên IWavePlayer (không có trong bản brief).
    // AudioRouter không đọc thuộc tính này; chỉ cần thoả mãn interface để biên dịch được.
    public WaveFormat OutputWaveFormat => InitFormat ?? new WaveFormat();

    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    public void Init(IWaveProvider waveProvider)
    {
        if (_throwOnInit is not null) throw _throwOnInit;
        InitCalled = true;
        InitFormat = waveProvider.WaveFormat;
    }

    public void Play()
    {
        PlayCalled = true;
        PlaybackState = PlaybackState.Playing;
        PlaybackState = PlaybackState.Stopped;
        PlaybackStopped?.Invoke(this, new StoppedEventArgs());
    }

    public void Pause() { }

    public void Stop()
    {
        StopCalled = true;
        PlaybackState = PlaybackState.Stopped;
        PlaybackStopped?.Invoke(this, new StoppedEventArgs());
    }

    public void Dispose() => DisposeCalled = true;
}

/// <summary>
/// Thiết bị phát giả. IAudioOutputDevice kế thừa IDisposable (COM MMDevice ở bản thật),
/// nên fake cũng phải triển khai Dispose() để là bản giả trung thực — Task 8 sẽ tái sử dụng
/// fake này và có thể kiểm tra rằng AudioRouter KHÔNG tự ý dispose thiết bị được truyền vào.
/// </summary>
public sealed class FakeAudioOutputDevice : IAudioOutputDevice
{
    private readonly Exception? _throwOnInit;

    public FakeAudioOutputDevice(string name, WaveFormat? mixFormat = null, Exception? throwOnInit = null)
    {
        FriendlyName = name;
        MixFormat = mixFormat ?? new WaveFormat(44100, 16, 2);
        _throwOnInit = throwOnInit;
    }

    public string FriendlyName { get; }
    public WaveFormat MixFormat { get; }
    public List<FakeWavePlayer> Players { get; } = new();
    public bool DisposeCalled { get; private set; }

    public IWavePlayer CreatePlayer()
    {
        var player = new FakeWavePlayer(_throwOnInit);
        Players.Add(player);
        return player;
    }

    public void Dispose() => DisposeCalled = true;
}

/// <summary>Adapter giả: trả nguyên nguồn, không gọi Media Foundation.</summary>
public sealed class PassThroughWaveFormatAdapter : IWaveFormatAdapter
{
    public List<WaveFormat> RequestedTargets { get; } = new();

    public IWaveProvider Adapt(IWaveProvider source, WaveFormat target)
    {
        RequestedTargets.Add(target);
        return source;
    }
}
