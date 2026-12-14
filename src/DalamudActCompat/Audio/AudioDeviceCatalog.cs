using NAudio.CoreAudioApi;

namespace DalamudActCompat.Audio;

/// <summary>
/// Enumerates and resolves active Windows WASAPI render endpoints so audio playback can be
/// routed independently of the Windows default speaker used by the game process.
/// </summary>
public static class AudioDeviceCatalog
{
    public static IReadOnlyList<AudioOutputDeviceInfo> GetActiveOutputDevices()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string? defaultId = null;
            try
            {
                using var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                defaultId = defaultDevice.ID;
            }
            catch
            {
                // Headless or audio-disabled hosts may have no default endpoint.
            }

            var results = new List<AudioOutputDeviceInfo>();
            var collection = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            for (var i = 0; i < collection.Count; i++)
            {
                using var device = collection[i];
                var id = device.ID ?? string.Empty;
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var name = string.IsNullOrWhiteSpace(device.FriendlyName) ? id : device.FriendlyName;
                results.Add(new AudioOutputDeviceInfo(
                    id,
                    name,
                    string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)));
            }

            return results
                .OrderByDescending(static item => item.IsDefault)
                .ThenBy(static item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>
    /// Opens the requested WASAPI output endpoint, falling back to the Windows default
    /// multimedia render device when <paramref name="deviceId"/> is empty or disconnected.
    /// Caller owns and must dispose the returned <see cref="MMDevice"/>.
    /// </summary>
    public static MMDevice? TryResolveOutputDevice(string? deviceId, out bool fellBackToDefault)
    {
        fellBackToDefault = false;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!string.IsNullOrWhiteSpace(deviceId))
            {
                try
                {
                    var selected = enumerator.GetDevice(deviceId);
                    if (selected is not null && selected.State == DeviceState.Active)
                    {
                        return selected;
                    }

                    selected?.Dispose();
                    fellBackToDefault = true;
                }
                catch
                {
                    fellBackToDefault = true;
                }
            }

            try
            {
                return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            }
            catch
            {
                return null;
            }
        }
        catch
        {
            return null;
        }
    }
}
