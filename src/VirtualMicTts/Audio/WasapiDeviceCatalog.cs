using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace VirtualMicTts.Audio;

public sealed class WasapiDeviceCatalog : IAudioDeviceCatalog, IDisposable
{
    private const int LatencyMs = 100;

    private readonly MMDeviceEnumerator _enumerator = new();

    public IAudioOutputDevice? FindByNameContains(string? match)
    {
        var devices = _enumerator
            .EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .ToList();

        var index = DeviceMatcher.FindIndex(devices.Select(d => d.FriendlyName).ToList(), match);

        for (var i = 0; i < devices.Count; i++)
        {
            if (i != index) devices[i].Dispose();
        }

        return index < 0 ? null : new WasapiOutputDevice(devices[index]);
    }

    public IAudioOutputDevice? GetDefaultOutput()
    {
        try
        {
            var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return new WasapiOutputDevice(device);
        }
        catch (Exception)
        {
            // Máy không có thiết bị phát nào đang hoạt động.
            return null;
        }
    }

    public void Dispose() => _enumerator.Dispose();

    private sealed class WasapiOutputDevice : IAudioOutputDevice
    {
        private readonly MMDevice _device;
        private bool _disposed;

        public WasapiOutputDevice(MMDevice device) => _device = device;

        public string FriendlyName => _device.FriendlyName;

        public WaveFormat MixFormat => _device.AudioClient.MixFormat;

        public IWavePlayer CreatePlayer() =>
            new WasapiOut(_device, AudioClientShareMode.Shared, useEventSync: false, LatencyMs);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _device.Dispose();
        }
    }
}
