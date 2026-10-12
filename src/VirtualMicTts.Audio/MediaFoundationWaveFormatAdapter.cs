using NAudio.MediaFoundation;
using NAudio.Wave;

namespace VirtualMicTts.Audio;

public sealed class MediaFoundationWaveFormatAdapter : IWaveFormatAdapter
{
    private const int ResamplerQuality = 60;

    public MediaFoundationWaveFormatAdapter() => MediaFoundationApi.Startup();

    public IWaveProvider Adapt(IWaveProvider source, WaveFormat target)
    {
        if (source.WaveFormat.Equals(target))
            return source;

        return new MediaFoundationResampler(source, target) { ResamplerQuality = ResamplerQuality };
    }
}
