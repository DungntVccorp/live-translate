using NAudio.Wave;

namespace VirtualMicTts.Audio;

/// <summary>
/// Tách việc resample ra khỏi AudioRouter để router test được mà không khởi động
/// Media Foundation.
/// </summary>
public interface IWaveFormatAdapter
{
    IWaveProvider Adapt(IWaveProvider source, WaveFormat target);
}
