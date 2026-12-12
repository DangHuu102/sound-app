using System;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace soundapp
{
    public sealed class AudioDeviceService : IDisposable
    {
        private readonly MMDeviceEnumerator _enumerator;
        private MMDevice? _currentDevice;
        private readonly object _lock = new object();

        public event Action<string>? DeviceChanged;
        public event Action<float>? VolumeChanged;
        public event Action<bool>? MuteChanged;

        public AudioDeviceService()
        {
            _enumerator = new MMDeviceEnumerator();
            RefreshCurrentDevice();
        }

        public void RefreshCurrentDevice()
        {
            lock (_lock)
            {
                try
                {
                    _currentDevice?.Dispose();
                    _currentDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    
                    string friendlyName = _currentDevice.FriendlyName;
                    float currentVol = _currentDevice.AudioEndpointVolume.MasterVolumeLevelScalar;
                    bool isMuted = _currentDevice.AudioEndpointVolume.Mute;

                    // Gọi event ra ngoài (UI sẽ hứng)
                    DeviceChanged?.Invoke(friendlyName.Length > 26 ? friendlyName.Substring(0, 26) + "…" : friendlyName);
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
                        _currentDevice.AudioEndpointVolume.MasterVolumeLevelScalar = volume;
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
            _currentDevice?.Dispose();
            _enumerator.Dispose();
        }
    }
}
