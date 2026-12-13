using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SoundMixerWidget.Helpers;
using SoundMixerWidget.Models;
using Application = System.Windows.Application;

namespace SoundMixerWidget.Services
{
    /// <summary>
    /// Non-blocking Windows Core Audio engine.
    /// All COM, process metadata, and icon extraction run on a dedicated MTA background thread
    /// so the WPF UI thread NEVER freezes or stutters.
    /// </summary>
    public class AudioMixerService : INotifyPropertyChanged, IDisposable
    {
        private const uint DEVICE_STATE_ACTIVE = 0x00000001;
        private const uint CLSCTX_ALL = 23;
        private const uint STGM_READ = 0;

        private static readonly PROPERTYKEY PKEY_Device_FriendlyName = new()
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 14
        };

        private static readonly Guid IID_IAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
        private static readonly Guid IID_IAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
        private static readonly Guid IID_IAudioMeterInformation = new("C02216F6-8C67-4B5B-9D00-D008E73E0064");

        // Worker thread & command queue
        private Thread? _workerThread;
        private readonly AutoResetEvent _wakeEvent = new(false);
        private readonly ConcurrentQueue<Action> _commandQueue = new();
        private volatile bool _running;
        private volatile bool _disposed;
        private volatile bool _deviceDirty;
        private volatile bool _isUiExpanded;
        private volatile bool _showSystemSounds = true;
        private volatile bool _hideInactiveApps = false;
        private volatile bool _showPeakMeters = true;

        // Per-slider drag grace period so background polling never fights user input
        private readonly ConcurrentDictionary<string, long> _userEditTimestamps = new(StringComparer.OrdinalIgnoreCase);
        private long _masterEditTimestamp;

        // Worker-thread-only caches & COM references
        private readonly Dictionary<int, CachedProcessMeta> _processCache = new();
        private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<ISimpleAudioVolume>> _sessionVolumes = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<IAudioMeterInformation>> _sessionMeters = new(StringComparer.OrdinalIgnoreCase);

        private IMMDeviceEnumerator? _enumerator;
        private DeviceNotificationClient? _notificationClient;
        private IMMDevice? _defaultDevice;
        private IAudioEndpointVolume? _endpointVolume;
        private IAudioMeterInformation? _masterMeter;
        private IAudioSessionManager2? _sessionManager;

        // UI-bound state
        private int _masterVolume;
        private bool _isMasterMuted;
        private float _masterPeak;
        private string _defaultDeviceId = string.Empty;
        private string _defaultDeviceName = "Dispositivo de Áudio";
        private string _defaultDeviceGlyph = "\uE7F5";

        public ObservableCollection<AudioDeviceInfo> Devices { get; } = new();
        public ObservableCollection<AudioSessionInfo> Sessions { get; } = new();

        public event Action? MasterAudioChanged;
        public event Action? DevicesChanged;
        public event PropertyChangedEventHandler? PropertyChanged;

        public int MasterVolume
        {
            get => _masterVolume;
            private set
            {
                if (_masterVolume != value)
                {
                    _masterVolume = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(MasterVolumeText));
                    OnPropertyChanged(nameof(MasterVolumeGlyph));
                    MasterAudioChanged?.Invoke();
                }
            }
        }

        public bool IsMasterMuted
        {
            get => _isMasterMuted;
            private set
            {
                if (_isMasterMuted != value)
                {
                    _isMasterMuted = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(MasterVolumeGlyph));
                    OnPropertyChanged(nameof(MasterMuteTooltip));
                    MasterAudioChanged?.Invoke();
                }
            }
        }

        public float MasterPeak
        {
            get => _masterPeak;
            private set
            {
                float clamped = Math.Clamp(value, 0f, 1f);
                if (Math.Abs(_masterPeak - clamped) > 0.01f)
                {
                    _masterPeak = clamped;
                    OnPropertyChanged();
                }
            }
        }

        public string DefaultDeviceId
        {
            get => _defaultDeviceId;
            private set { if (_defaultDeviceId != value) { _defaultDeviceId = value; OnPropertyChanged(); } }
        }

        public string DefaultDeviceName
        {
            get => _defaultDeviceName;
            private set { if (_defaultDeviceName != value) { _defaultDeviceName = value; OnPropertyChanged(); } }
        }

        public string DefaultDeviceGlyph
        {
            get => _defaultDeviceGlyph;
            private set { if (_defaultDeviceGlyph != value) { _defaultDeviceGlyph = value; OnPropertyChanged(); } }
        }

        public string MasterVolumeText => $"{MasterVolume}%";
        public string MasterMuteTooltip => IsMasterMuted ? "Ativar som principal" : "Silenciar som principal";

        public string MasterVolumeGlyph
        {
            get
            {
                if (IsMasterMuted) return "\uE74F";
                if (MasterVolume == 0) return "\uE992";
                if (MasterVolume <= 33) return "\uE993";
                if (MasterVolume <= 66) return "\uE994";
                return "\uE995";
            }
        }

        public void Start()
        {
            if (_running) return;
            _running = true;

            _workerThread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "SoundMixer-CoreAudio-Worker"
            };
            _workerThread.SetApartmentState(ApartmentState.MTA);
            _workerThread.Start();
            AppLogger.Log("AudioMixerService background worker started.");
        }

        public void Configure(bool showSystemSounds, bool hideInactiveApps, bool showPeakMeters)
        {
            _showSystemSounds = showSystemSounds;
            _hideInactiveApps = hideInactiveApps;
            _showPeakMeters = showPeakMeters;

            if (!showPeakMeters)
            {
                MasterPeak = 0;
                foreach (var s in Sessions) s.PeakLevel = 0;
            }

            EnqueueCommand(WorkerRefreshSessions);
        }

        public void SetUiExpanded(bool expanded)
        {
            _isUiExpanded = expanded;
            if (expanded)
            {
                EnqueueCommand(WorkerRefreshSessions);
            }
            else
            {
                MasterPeak = 0;
                foreach (var s in Sessions) s.PeakLevel = 0;
            }
        }

        public void RefreshDevices()
        {
            EnqueueCommand(WorkerRefreshDevices);
        }

        public void SetDefaultOutputDevice(string deviceId)
        {
            if (string.IsNullOrWhiteSpace(deviceId)) return;
            EnqueueCommand(() => WorkerSetDefaultOutputDevice(deviceId));
        }

        public void SetMasterVolume(int percent)
        {
            int clamped = Math.Clamp(percent, 0, 100);
            Interlocked.Exchange(ref _masterEditTimestamp, Environment.TickCount64);

            // Optimistic UI update (instant slider response)
            MasterVolume = clamped;
            if (clamped > 0 && IsMasterMuted) IsMasterMuted = false;

            EnqueueCommand(() =>
            {
                if (_endpointVolume == null) return;
                try
                {
                    var ctx = Guid.Empty;
                    _endpointVolume.SetMasterVolumeLevelScalar(clamped / 100f, ref ctx);
                    if (clamped > 0)
                    {
                        _endpointVolume.GetMute(out bool muted);
                        if (muted) _endpointVolume.SetMute(false, ref ctx);
                    }
                }
                catch { }
            });
        }

        public void AdjustMasterVolume(int deltaPercent)
        {
            SetMasterVolume(MasterVolume + deltaPercent);
        }

        public void ToggleMasterMute()
        {
            bool next = !IsMasterMuted;
            Interlocked.Exchange(ref _masterEditTimestamp, Environment.TickCount64);
            IsMasterMuted = next;

            EnqueueCommand(() =>
            {
                if (_endpointVolume == null) return;
                try
                {
                    var ctx = Guid.Empty;
                    _endpointVolume.SetMute(next, ref ctx);
                }
                catch { }
            });
        }

        public void SetSessionVolume(string sessionKey, int percent)
        {
            int clamped = Math.Clamp(percent, 0, 100);
            _userEditTimestamps[sessionKey] = Environment.TickCount64;

            // Optimistic UI update
            var model = Sessions.FirstOrDefault(s => s.SessionId == sessionKey);
            if (model != null)
            {
                model.VolumePercent = clamped;
                if (clamped > 0 && model.IsMuted) model.IsMuted = false;
            }

            EnqueueCommand(() =>
            {
                if (!_sessionVolumes.TryGetValue(sessionKey, out var vols)) return;
                var ctx = Guid.Empty;
                foreach (var vol in vols)
                {
                    try
                    {
                        vol.SetMasterVolume(clamped / 100f, ref ctx);
                        if (clamped > 0)
                        {
                            vol.GetMute(out bool muted);
                            if (muted) vol.SetMute(false, ref ctx);
                        }
                    }
                    catch { }
                }
            });
        }

        public void ToggleSessionMute(string sessionKey)
        {
            var model = Sessions.FirstOrDefault(s => s.SessionId == sessionKey);
            if (model == null) return;

            bool next = !model.IsMuted;
            _userEditTimestamps[sessionKey] = Environment.TickCount64;
            model.IsMuted = next;

            EnqueueCommand(() =>
            {
                if (!_sessionVolumes.TryGetValue(sessionKey, out var vols)) return;
                var ctx = Guid.Empty;
                foreach (var vol in vols)
                {
                    try { vol.SetMute(next, ref ctx); } catch { }
                }
            });
        }

        internal void OnSystemDevicesChanged()
        {
            _deviceDirty = true;
            try { _wakeEvent.Set(); } catch { }
        }

        private void EnqueueCommand(Action action)
        {
            if (_disposed) return;
            _commandQueue.Enqueue(action);
            try { _wakeEvent.Set(); } catch { }
        }

        // ==================== BACKGROUND WORKER LOOP (MTA) ====================

        private void WorkerLoop()
        {
            try
            {
                _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                _notificationClient = new DeviceNotificationClient(this);
                _enumerator.RegisterEndpointNotificationCallback(_notificationClient);

                WorkerBindDefaultDevice();
                WorkerRefreshDevices();
                WorkerRefreshMaster();
                WorkerRefreshSessions();
            }
            catch (Exception ex)
            {
                AppLogger.Log($"AudioMixerService worker init failed: {ex.Message}");
            }

            long lastMasterPoll = 0;
            long lastSessionPoll = 0;
            long lastMeterPoll = 0;

            while (_running && !_disposed)
            {
                // Drain queued user commands immediately
                while (_commandQueue.TryDequeue(out var cmd))
                {
                    if (!_running || _disposed) break;
                    try { cmd(); } catch { }
                }

                if (_deviceDirty)
                {
                    _deviceDirty = false;
                    WorkerBindDefaultDevice();
                    WorkerRefreshDevices();
                    WorkerRefreshMaster();
                    WorkerRefreshSessions();
                }

                long now = Environment.TickCount64;

                // Poll master volume every 300ms
                if (now - lastMasterPoll >= 300)
                {
                    lastMasterPoll = now;
                    WorkerRefreshMaster();
                }

                // Poll per-app sessions every 1200ms (only when UI is visible)
                if (_isUiExpanded && now - lastSessionPoll >= 1200)
                {
                    lastSessionPoll = now;
                    WorkerRefreshSessions();
                }

                // Poll peak meters every 85ms (only when UI is visible and meters enabled)
                if (_isUiExpanded && _showPeakMeters && now - lastMeterPoll >= 85)
                {
                    lastMeterPoll = now;
                    WorkerUpdatePeaks();
                }

                int sleepMs = (_isUiExpanded && _showPeakMeters) ? 70 : 250;
                _wakeEvent.WaitOne(sleepMs);
            }

            WorkerCleanup();
        }

        private void WorkerCleanup()
        {
            try
            {
                if (_enumerator != null && _notificationClient != null)
                {
                    _enumerator.UnregisterEndpointNotificationCallback(_notificationClient);
                }
            }
            catch { }

            WorkerReleaseDefaultDevice();

            if (_enumerator != null)
            {
                try { Marshal.ReleaseComObject(_enumerator); } catch { }
                _enumerator = null;
            }
        }

        private void WorkerReleaseDefaultDevice()
        {
            WorkerReleaseSessions();

            if (_sessionManager != null) { try { Marshal.ReleaseComObject(_sessionManager); } catch { } _sessionManager = null; }
            if (_masterMeter != null) { try { Marshal.ReleaseComObject(_masterMeter); } catch { } _masterMeter = null; }
            if (_endpointVolume != null) { try { Marshal.ReleaseComObject(_endpointVolume); } catch { } _endpointVolume = null; }
            if (_defaultDevice != null) { try { Marshal.ReleaseComObject(_defaultDevice); } catch { } _defaultDevice = null; }
        }

        private void WorkerReleaseSessions()
        {
            foreach (var list in _sessionVolumes.Values)
            {
                foreach (var v in list)
                {
                    try { Marshal.ReleaseComObject(v); } catch { }
                }
            }
            _sessionVolumes.Clear();
            _sessionMeters.Clear();
        }

        private void WorkerBindDefaultDevice()
        {
            if (_enumerator == null) return;
            WorkerReleaseDefaultDevice();

            try
            {
                int hr = _enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out _defaultDevice);
                if (hr != 0 || _defaultDevice == null)
                {
                    PostToUi(() =>
                    {
                        DefaultDeviceId = string.Empty;
                        DefaultDeviceName = "Nenhum dispositivo de saída";
                        DefaultDeviceGlyph = "\uE74F";
                    });
                    return;
                }

                _defaultDevice.GetId(out var id);
                string devId = id ?? string.Empty;
                var friendly = GetDeviceFriendlyName(_defaultDevice);
                string devName = string.IsNullOrWhiteSpace(friendly) ? "Alto-falantes" : friendly;
                string glyph = new AudioDeviceInfo { FriendlyName = devName }.DeviceIconGlyph;

                var iidVol = IID_IAudioEndpointVolume;
                if (_defaultDevice.Activate(ref iidVol, CLSCTX_ALL, IntPtr.Zero, out var volObj) == 0)
                    _endpointVolume = volObj as IAudioEndpointVolume;

                var iidMeter = IID_IAudioMeterInformation;
                if (_defaultDevice.Activate(ref iidMeter, CLSCTX_ALL, IntPtr.Zero, out var meterObj) == 0)
                    _masterMeter = meterObj as IAudioMeterInformation;

                var iidSess = IID_IAudioSessionManager2;
                if (_defaultDevice.Activate(ref iidSess, CLSCTX_ALL, IntPtr.Zero, out var sessObj) == 0)
                    _sessionManager = sessObj as IAudioSessionManager2;

                PostToUi(() =>
                {
                    DefaultDeviceId = devId;
                    DefaultDeviceName = devName;
                    DefaultDeviceGlyph = glyph;
                });
            }
            catch (Exception ex)
            {
                AppLogger.Log($"WorkerBindDefaultDevice error: {ex.Message}");
            }
        }

        private void WorkerRefreshDevices()
        {
            if (_enumerator == null || _disposed) return;

            try
            {
                if (_enumerator.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE_ACTIVE, out var collection) != 0 || collection == null)
                    return;

                string currentDefId = string.Empty;
                try { _defaultDevice?.GetId(out currentDefId); } catch { }

                var found = new List<AudioDeviceInfo>();
                try
                {
                    collection.GetCount(out uint count);
                    for (uint i = 0; i < count; i++)
                    {
                        if (collection.Item(i, out var dev) == 0 && dev != null)
                        {
                            try
                            {
                                dev.GetId(out var devId);
                                var name = GetDeviceFriendlyName(dev);
                                found.Add(new AudioDeviceInfo
                                {
                                    Id = devId ?? string.Empty,
                                    FriendlyName = string.IsNullOrWhiteSpace(name) ? "Dispositivo de Áudio" : name,
                                    IsDefault = string.Equals(devId, currentDefId, StringComparison.OrdinalIgnoreCase)
                                });
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(dev);
                            }
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(collection);
                }

                PostToUi(() =>
                {
                    bool changed = found.Count != Devices.Count;
                    if (!changed)
                    {
                        for (int i = 0; i < found.Count; i++)
                        {
                            if (found[i].Id != Devices[i].Id ||
                                found[i].FriendlyName != Devices[i].FriendlyName ||
                                found[i].IsDefault != Devices[i].IsDefault)
                            {
                                changed = true;
                                break;
                            }
                        }
                    }

                    if (changed)
                    {
                        Devices.Clear();
                        foreach (var d in found) Devices.Add(d);
                        DevicesChanged?.Invoke();
                    }
                });
            }
            catch (Exception ex)
            {
                AppLogger.Log($"WorkerRefreshDevices error: {ex.Message}");
            }
        }

        private void WorkerSetDefaultOutputDevice(string deviceId)
        {
            try
            {
                var policyConfig = (IPolicyConfig)new PolicyConfigClientComObject();
                try
                {
                    policyConfig.SetDefaultEndpoint(deviceId, ERole.eConsole);
                    policyConfig.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
                    policyConfig.SetDefaultEndpoint(deviceId, ERole.eCommunications);
                }
                finally
                {
                    Marshal.ReleaseComObject(policyConfig);
                }

                WorkerBindDefaultDevice();
                WorkerRefreshDevices();
                WorkerRefreshMaster();
                WorkerRefreshSessions();
            }
            catch (Exception ex)
            {
                AppLogger.Log($"WorkerSetDefaultOutputDevice error: {ex.Message}");
            }
        }

        private void WorkerRefreshMaster()
        {
            if (_endpointVolume == null || _disposed) return;

            // Respect user-drag grace period (400ms)
            if (Environment.TickCount64 - Interlocked.Read(ref _masterEditTimestamp) < 400)
                return;

            try
            {
                int volPct = -1;
                bool? muted = null;

                if (_endpointVolume.GetMasterVolumeLevelScalar(out float scalar) == 0)
                    volPct = (int)Math.Round(scalar * 100f);

                if (_endpointVolume.GetMute(out bool m) == 0)
                    muted = m;

                if (volPct >= 0 || muted.HasValue)
                {
                    PostToUi(() =>
                    {
                        if (Environment.TickCount64 - Interlocked.Read(ref _masterEditTimestamp) < 400) return;
                        if (volPct >= 0) MasterVolume = volPct;
                        if (muted.HasValue) IsMasterMuted = muted.Value;
                    });
                }
            }
            catch { }
        }

        private void WorkerRefreshSessions()
        {
            if (_sessionManager == null || _disposed) return;

            WorkerReleaseSessions();

            var grouped = new Dictionary<string, SessionSnapshot>(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (_sessionManager.GetSessionEnumerator(out var enumerator) != 0 || enumerator == null)
                    return;

                try
                {
                    enumerator.GetCount(out int count);
                    for (int i = 0; i < count; i++)
                    {
                        if (enumerator.GetSession(i, out var ctrl) != 0 || ctrl == null)
                            continue;

                        try
                        {
                            if (ctrl is not IAudioSessionControl2 ctrl2) continue;

                            ctrl2.GetState(out var state);
                            if (state == AudioSessionState.Expired) continue;

                            bool isSysSounds = ctrl2.IsSystemSoundsSession() == 0;
                            if (isSysSounds && !_showSystemSounds) continue;

                            bool isActive = state == AudioSessionState.Active;
                            if (!isSysSounds && _hideInactiveApps && !isActive) continue;

                            ctrl2.GetProcessId(out uint pid);

                            if (ctrl is not ISimpleAudioVolume simpleVol) continue;
                            simpleVol.GetMasterVolume(out float volScalar);
                            simpleVol.GetMute(out bool isMuted);

                            string key;
                            string displayName;
                            string procName = string.Empty;
                            ImageSource? icon = null;

                            if (isSysSounds)
                            {
                                key = "__SYSTEM_SOUNDS__";
                                displayName = "Sons do Sistema";
                                procName = "System";
                            }
                            else
                            {
                                (displayName, procName, icon) = ResolveProcessInfoCached((int)pid, ctrl2);
                                key = !string.IsNullOrWhiteSpace(procName)
                                    ? $"app:{procName.ToLowerInvariant()}"
                                    : $"pid:{pid}";
                            }

                            if (!_sessionVolumes.TryGetValue(key, out var volList))
                            {
                                volList = new List<ISimpleAudioVolume>();
                                _sessionVolumes[key] = volList;
                            }
                            volList.Add(simpleVol);

                            if (ctrl is IAudioMeterInformation meter)
                            {
                                if (!_sessionMeters.TryGetValue(key, out var meterList))
                                {
                                    meterList = new List<IAudioMeterInformation>();
                                    _sessionMeters[key] = meterList;
                                }
                                meterList.Add(meter);
                            }

                            int volPct = (int)Math.Round(volScalar * 100f);

                            if (grouped.TryGetValue(key, out var existing))
                            {
                                existing.IsActive |= isActive;
                                if (isActive)
                                {
                                    existing.VolumePercent = volPct;
                                    existing.IsMuted = isMuted;
                                }
                                if (existing.AppIcon == null && icon != null)
                                    existing.AppIcon = icon;
                            }
                            else
                            {
                                grouped[key] = new SessionSnapshot
                                {
                                    Key = key,
                                    ProcessId = (int)pid,
                                    ProcessName = procName,
                                    DisplayName = displayName,
                                    VolumePercent = volPct,
                                    IsMuted = isMuted,
                                    IsActive = isActive,
                                    IsSystemSounds = isSysSounds,
                                    AppIcon = icon
                                };
                            }

                            ctrl = null!;
                        }
                        finally
                        {
                            if (ctrl != null)
                            {
                                try { Marshal.ReleaseComObject(ctrl); } catch { }
                            }
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(enumerator);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log($"WorkerRefreshSessions error: {ex.Message}");
            }

            var ordered = grouped.Values
                .OrderBy(s => s.IsSystemSounds ? 1 : (s.IsActive ? 0 : 2))
                .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            PostToUi(() => ApplySessionsToUi(ordered));
        }

        private void ApplySessionsToUi(List<SessionSnapshot> ordered)
        {
            if (_disposed) return;

            long now = Environment.TickCount64;
            var validKeys = new HashSet<string>(ordered.Select(o => o.Key), StringComparer.OrdinalIgnoreCase);

            for (int i = Sessions.Count - 1; i >= 0; i--)
            {
                if (!validKeys.Contains(Sessions[i].SessionId))
                {
                    Sessions.RemoveAt(i);
                }
            }

            for (int i = 0; i < ordered.Count; i++)
            {
                var snap = ordered[i];
                bool recentlyEdited = _userEditTimestamps.TryGetValue(snap.Key, out long ts) && (now - ts < 450);

                var existing = Sessions.FirstOrDefault(s => s.SessionId == snap.Key);
                if (existing != null)
                {
                    existing.DisplayName = snap.DisplayName;
                    existing.IsActive = snap.IsActive;
                    if (!recentlyEdited)
                    {
                        existing.VolumePercent = snap.VolumePercent;
                        existing.IsMuted = snap.IsMuted;
                    }
                    if (existing.AppIcon == null && snap.AppIcon != null)
                    {
                        existing.AppIcon = snap.AppIcon;
                    }

                    int currentIdx = Sessions.IndexOf(existing);
                    if (currentIdx != i && currentIdx >= 0 && i < Sessions.Count)
                    {
                        Sessions.Move(currentIdx, i);
                    }
                }
                else
                {
                    var item = new AudioSessionInfo
                    {
                        SessionId = snap.Key,
                        ProcessId = snap.ProcessId,
                        ProcessName = snap.ProcessName,
                        DisplayName = snap.DisplayName,
                        VolumePercent = snap.VolumePercent,
                        IsMuted = snap.IsMuted,
                        IsActive = snap.IsActive,
                        IsSystemSounds = snap.IsSystemSounds,
                        AppIcon = snap.AppIcon
                    };

                    if (i < Sessions.Count)
                        Sessions.Insert(i, item);
                    else
                        Sessions.Add(item);
                }
            }
        }

        private void WorkerUpdatePeaks()
        {
            if (_disposed || !_isUiExpanded || !_showPeakMeters) return;

            float masterPeak = 0f;
            try
            {
                if (_masterMeter != null && !IsMasterMuted && _masterMeter.GetPeakValue(out float p) == 0)
                    masterPeak = p;
            }
            catch { }

            var sessionPeaks = new Dictionary<string, float>(_sessionMeters.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in _sessionMeters)
            {
                float maxP = 0f;
                foreach (var m in kvp.Value)
                {
                    try
                    {
                        if (m.GetPeakValue(out float p) == 0 && p > maxP)
                            maxP = p;
                    }
                    catch { }
                }
                sessionPeaks[kvp.Key] = maxP;
            }

            PostToUi(() =>
            {
                MasterPeak = masterPeak;
                foreach (var s in Sessions)
                {
                    if (s.IsMuted)
                    {
                        s.PeakLevel = 0;
                    }
                    else if (sessionPeaks.TryGetValue(s.SessionId, out float p))
                    {
                        s.PeakLevel = p;
                    }
                }
            });
        }

        private (string DisplayName, string ProcessName, ImageSource? Icon) ResolveProcessInfoCached(int pid, IAudioSessionControl2 ctrl2)
        {
            if (pid > 0 && _processCache.TryGetValue(pid, out var cached))
            {
                return (cached.DisplayName, cached.ProcessName, cached.Icon);
            }

            string displayName = string.Empty;
            string procName = string.Empty;
            ImageSource? icon = null;

            try
            {
                ctrl2.GetDisplayName(out var sessionDisplay);
                if (!string.IsNullOrWhiteSpace(sessionDisplay) && !sessionDisplay.StartsWith("@", StringComparison.Ordinal))
                {
                    displayName = sessionDisplay.Trim();
                }
            }
            catch { }

            if (pid > 0)
            {
                try
                {
                    using var proc = Process.GetProcessById(pid);
                    procName = proc.ProcessName;

                    string? exePath = null;
                    try { exePath = proc.MainModule?.FileName; } catch { }

                    if (string.IsNullOrWhiteSpace(displayName))
                    {
                        if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                        {
                            try
                            {
                                var fvi = FileVersionInfo.GetVersionInfo(exePath);
                                if (!string.IsNullOrWhiteSpace(fvi.FileDescription))
                                    displayName = fvi.FileDescription.Trim();
                                else if (!string.IsNullOrWhiteSpace(fvi.ProductName))
                                    displayName = fvi.ProductName.Trim();
                            }
                            catch { }
                        }

                        if (string.IsNullOrWhiteSpace(displayName))
                        {
                            displayName = FormatProcessName(procName);
                        }
                    }

                    if (!string.IsNullOrEmpty(exePath))
                    {
                        icon = GetCachedIcon(exePath);
                    }
                }
                catch
                {
                    if (string.IsNullOrWhiteSpace(displayName))
                        displayName = $"Aplicativo ({pid})";
                }
            }

            if (string.IsNullOrWhiteSpace(displayName))
                displayName = "Aplicativo de Áudio";

            if (pid > 0)
            {
                // Cap cache size to avoid unbounded growth over long sessions
                if (_processCache.Count > 250) _processCache.Clear();
                _processCache[pid] = new CachedProcessMeta(displayName, procName, icon);
            }

            return (displayName, procName, icon);
        }

        private static string FormatProcessName(string procName)
        {
            if (string.IsNullOrWhiteSpace(procName)) return "Aplicativo";
            return procName.ToLowerInvariant() switch
            {
                "chrome" => "Google Chrome",
                "msedge" => "Microsoft Edge",
                "firefox" => "Mozilla Firefox",
                "brave" => "Brave Browser",
                "opera" => "Opera",
                "spotify" => "Spotify",
                "discord" => "Discord",
                "steam" or "steamwebhelper" => "Steam",
                "vlc" => "VLC Media Player",
                "whatsapp" => "WhatsApp",
                "telegram" => "Telegram",
                "obs64" or "obs32" => "OBS Studio",
                "code" => "Visual Studio Code",
                _ => char.ToUpper(procName[0]) + procName[1..]
            };
        }

        private ImageSource? GetCachedIcon(string exePath)
        {
            if (_iconCache.TryGetValue(exePath, out var cached))
                return cached;

            ImageSource? result = null;
            try
            {
                if (File.Exists(exePath))
                {
                    using var ico = Icon.ExtractAssociatedIcon(exePath);
                    if (ico != null)
                    {
                        var src = Imaging.CreateBitmapSourceFromHIcon(
                            ico.Handle,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        result = src;
                    }
                }
            }
            catch { }

            _iconCache[exePath] = result;
            return result;
        }

        private static string GetDeviceFriendlyName(IMMDevice device)
        {
            try
            {
                if (device.OpenPropertyStore(STGM_READ, out var store) == 0 && store != null)
                {
                    try
                    {
                        var key = PKEY_Device_FriendlyName;
                        if (store.GetValue(ref key, out var pv) == 0)
                        {
                            try { return pv.GetStringValue() ?? string.Empty; }
                            finally { PropVariantNative.PropVariantClear(ref pv); }
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(store);
                    }
                }
            }
            catch { }
            return string.Empty;
        }

        private static void PostToUi(Action action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.HasShutdownStarted) return;
            dispatcher.BeginInvoke(DispatcherPriority.Background, action);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _running = false;

            try { _wakeEvent.Set(); } catch { }
            try { _workerThread?.Join(800); } catch { }
            try { _wakeEvent.Dispose(); } catch { }
        }

        private void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        private sealed record CachedProcessMeta(string DisplayName, string ProcessName, ImageSource? Icon);

        private sealed class SessionSnapshot
        {
            public string Key { get; set; } = string.Empty;
            public int ProcessId { get; set; }
            public string ProcessName { get; set; } = string.Empty;
            public string DisplayName { get; set; } = string.Empty;
            public int VolumePercent { get; set; }
            public bool IsMuted { get; set; }
            public bool IsActive { get; set; }
            public bool IsSystemSounds { get; set; }
            public ImageSource? AppIcon { get; set; }
        }

        private sealed class DeviceNotificationClient : IMMNotificationClient
        {
            private readonly AudioMixerService _owner;
            public DeviceNotificationClient(AudioMixerService owner) => _owner = owner;

            public void OnDeviceStateChanged(string deviceId, uint newState) => _owner.OnSystemDevicesChanged();
            public void OnDeviceAdded(string pwstrDeviceId) => _owner.OnSystemDevicesChanged();
            public void OnDeviceRemoved(string deviceId) => _owner.OnSystemDevicesChanged();
            public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string defaultDeviceId)
            {
                if (flow == EDataFlow.eRender && role == ERole.eMultimedia)
                    _owner.OnSystemDevicesChanged();
            }
            public void OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) { }
        }
    }
}
