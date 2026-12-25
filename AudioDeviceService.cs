using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace soundapp
{
    public sealed class AudioOutputDeviceInfo
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public bool IsDefault { get; init; }
        public string DisplayName => IsDefault ? $"{Name} (Mặc định)" : Name;
        public override string ToString() => DisplayName;
    }

    public sealed class AudioDeviceService : IDisposable
    {
        private readonly MMDeviceEnumerator _enumerator;
        private MMDevice? _currentDevice;
        private string? _selectedDeviceId;
        private readonly object _lock = new();

        public event Action<string>? DeviceChanged;
        public event Action<float>? VolumeChanged;
        public event Action<bool>? MuteChanged;

        public string? SelectedDeviceId => _selectedDeviceId;

        public AudioDeviceService()
        {
            _enumerator = new MMDeviceEnumerator();
            RefreshCurrentDevice();
        }

        public List<AudioOutputDeviceInfo> GetActiveOutputDevices()
        {
            var list = new List<AudioOutputDeviceInfo>();
            lock (_lock)
            {
                try
                {
                    string defaultId = "";
                    try
                    {
                        using var def = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                        defaultId = def.ID;
                    }
                    catch { }

                    var endpoints = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                    foreach (var dev in endpoints)
                    {
                        try
                        {
                            list.Add(new AudioOutputDeviceInfo
                            {
                                Id = dev.ID,
                                Name = dev.FriendlyName,
                                IsDefault = string.Equals(dev.ID, defaultId, StringComparison.OrdinalIgnoreCase)
                            });
                        }
                        finally
                        {
                            dev.Dispose();
                        }
                    }
                }
                catch { }
            }

            return list.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name).ToList();
        }

        public MMDevice? ResolvePlaybackDevice()
        {
            lock (_lock)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(_selectedDeviceId))
                    {
                        var dev = _enumerator.GetDevice(_selectedDeviceId);
                        if (dev != null && dev.State == DeviceState.Active)
                            return dev;
                        dev?.Dispose();
                    }
                }
                catch { }

                try
                {
                    return _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                }
                catch
                {
                    return null;
                }
            }
        }

        public void SelectOutputDevice(string? deviceId)
        {
            lock (_lock)
            {
                _selectedDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
            }
            RefreshCurrentDevice();
        }

        public void RefreshCurrentDevice()
        {
            lock (_lock)
            {
                try
                {
                    _currentDevice?.Dispose();
                    _currentDevice = null;

                    if (!string.IsNullOrWhiteSpace(_selectedDeviceId))
                    {
                        try
                        {
                            var chosen = _enumerator.GetDevice(_selectedDeviceId);
                            if (chosen != null && chosen.State == DeviceState.Active)
                                _currentDevice = chosen;
                            else
                                chosen?.Dispose();
                        }
                        catch { }
                    }

                    _currentDevice ??= _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

                    string friendlyName = _currentDevice.FriendlyName;
                    float currentVol = _currentDevice.AudioEndpointVolume.MasterVolumeLevelScalar;
                    bool isMuted = _currentDevice.AudioEndpointVolume.Mute;

                    DeviceChanged?.Invoke(friendlyName.Length > 34 ? friendlyName.Substring(0, 34) + "…" : friendlyName);
                    VolumeChanged?.Invoke(currentVol);
                    MuteChanged?.Invoke(isMuted);
                }
                catch
                {
                    DeviceChanged?.Invoke("Không tìm thấy thiết bị");
                }
            }
        }

        public void SetMasterVolumeAsync(float volume)
        {
            lock (_lock)
            {
                try
                {
                    if (_currentDevice != null)
                        _currentDevice.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume, 0f, 1f);
                }
                catch (COMException)
                {
                    RefreshCurrentDevice();
                }
                catch { }
            }
        }

        public void ToggleMuteAsync()
        {
            lock (_lock)
            {
                try
                {
                    if (_currentDevice != null)
                    {
                        bool nextMute = !_currentDevice.AudioEndpointVolume.Mute;
                        _currentDevice.AudioEndpointVolume.Mute = nextMute;
                        MuteChanged?.Invoke(nextMute);
                    }
                }
                catch (COMException)
                {
                    RefreshCurrentDevice();
                }
                catch { }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _currentDevice?.Dispose();
                _currentDevice = null;
                _enumerator.Dispose();
            }
        }
    }
}
