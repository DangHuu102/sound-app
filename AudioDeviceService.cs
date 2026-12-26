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

    /// <summary>
    /// Quản lý thiết bị đầu ra WASAPI và tự động phát hiện rút/cắm tai nghe, loa Bluetooth (MMDeviceNotificationClient).
    /// </summary>
    public sealed class AudioDeviceService : IDisposable
    {
        private readonly MMDeviceEnumerator _enumerator;
        private readonly MMDeviceNotificationClient? _notificationClient;
        private MMDevice? _currentDevice;
        private string? _selectedDeviceId;
        private string? _lastActiveDeviceId;
        private readonly object _lock = new();
        private bool _disposed = false;
        private long _lastNotifyTick = 0;
        private long _lastUnplugTick = 0;

        public event Action<string>? DeviceChanged;
        public event Action<float>? VolumeChanged;
        public event Action<bool>? MuteChanged;
        public event Action<bool, bool>? DevicesTopologyChanged; // (needsPlaybackRecover, wasDeviceRemoved)

        public string? SelectedDeviceId => _selectedDeviceId;

        public AudioDeviceService()
        {
            _enumerator = new MMDeviceEnumerator();
            try
            {
                _notificationClient = _enumerator.CreateNotificationClient();
                _notificationClient.DeviceAdded += (_, _) => RaiseTopologyDebounced(false, false);
                _notificationClient.DeviceRemoved += (_, e) => HandleDeviceRemovedOrInactive(e.DeviceId);
                _notificationClient.DeviceStateChanged += (_, e) =>
                {
                    if (e.NewState != DeviceState.Active)
                        HandleDeviceRemovedOrInactive(e.DeviceId);
                    else
                        RaiseTopologyDebounced(false, false);
                };
                _notificationClient.DefaultDeviceChanged += (_, e) =>
                {
                    if (e.Flow != DataFlow.Render || e.Role != Role.Multimedia) return;
                    bool followingDefault = string.IsNullOrWhiteSpace(_selectedDeviceId);
                    // Nếu thiết bị đang phát vừa bị rút trong 1.5 giây gần đây, tránh kích hoạt lại làm mất trạng thái Anti-Blast Pause
                    bool recentUnplug = (Environment.TickCount64 - _lastUnplugTick) < 1500;
                    if (recentUnplug)
                    {
                        RaiseTopologyDebounced(false, false);
                        return;
                    }
                    RaiseTopologyDebounced(followingDefault, false);
                };
            }
            catch { }

            RefreshCurrentDevice();
        }

        private void HandleDeviceRemovedOrInactive(string? deviceId)
        {
            bool lostSelected = !string.IsNullOrWhiteSpace(_selectedDeviceId)
                && !string.IsNullOrWhiteSpace(deviceId)
                && string.Equals(_selectedDeviceId, deviceId, StringComparison.OrdinalIgnoreCase);

            bool lostCurrent = !string.IsNullOrWhiteSpace(_lastActiveDeviceId)
                && !string.IsNullOrWhiteSpace(deviceId)
                && string.Equals(_lastActiveDeviceId, deviceId, StringComparison.OrdinalIgnoreCase);

            bool lostActive = lostSelected || lostCurrent;

            if (lostSelected)
            {
                lock (_lock) _selectedDeviceId = null;
            }
            if (lostActive)
            {
                _lastUnplugTick = Environment.TickCount64;
            }
            RaiseTopologyDebounced(lostActive, wasDeviceRemoved: lostActive);
        }

        private void RaiseTopologyDebounced(bool needsPlaybackRecover, bool wasDeviceRemoved)
        {
            if (_disposed) return;
            long now = Environment.TickCount64;
            if (now - _lastNotifyTick < 350 && !needsPlaybackRecover) return;
            _lastNotifyTick = now;

            RefreshCurrentDevice();
            DevicesTopologyChanged?.Invoke(needsPlaybackRecover, wasDeviceRemoved);
        }

        public List<AudioOutputDeviceInfo> GetActiveOutputDevices()
        {
            var list = new List<AudioOutputDeviceInfo>();
            lock (_lock)
            {
                if (_disposed) return list;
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
                if (_disposed) return null;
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
            string? notifyName = null;
            float? notifyVol = null;
            bool? notifyMute = null;

            lock (_lock)
            {
                if (_disposed) return;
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
                    _lastActiveDeviceId = _currentDevice.ID;

                    string friendlyName = _currentDevice.FriendlyName;
                    notifyName = friendlyName.Length > 34 ? friendlyName.Substring(0, 34) + "…" : friendlyName;
                    notifyVol = _currentDevice.AudioEndpointVolume.MasterVolumeLevelScalar;
                    notifyMute = _currentDevice.AudioEndpointVolume.Mute;
                }
                catch
                {
                    notifyName = "Không tìm thấy thiết bị";
                }
            }

            // Phát sự kiện NGOÀI lock để tránh tuyệt đối deadlock AB-BA giữa COM audio thread và WPF UI thread!
            if (notifyName != null) DeviceChanged?.Invoke(notifyName);
            if (notifyVol.HasValue) VolumeChanged?.Invoke(notifyVol.Value);
            if (notifyMute.HasValue) MuteChanged?.Invoke(notifyMute.Value);
        }

        public void SetMasterVolumeAsync(float volume)
        {
            lock (_lock)
            {
                if (_disposed) return;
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
            bool? changedMute = null;
            bool needRefresh = false;
            lock (_lock)
            {
                if (_disposed) return;
                try
                {
                    if (_currentDevice != null)
                    {
                        bool nextMute = !_currentDevice.AudioEndpointVolume.Mute;
                        _currentDevice.AudioEndpointVolume.Mute = nextMute;
                        changedMute = nextMute;
                    }
                }
                catch (COMException)
                {
                    needRefresh = true;
                }
                catch { }
            }

            if (needRefresh) RefreshCurrentDevice();
            else if (changedMute.HasValue) MuteChanged?.Invoke(changedMute.Value);
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                try { _notificationClient?.Dispose(); } catch { }
                _currentDevice?.Dispose();
                _currentDevice = null;
                _enumerator.Dispose();
            }
        }
    }
}
