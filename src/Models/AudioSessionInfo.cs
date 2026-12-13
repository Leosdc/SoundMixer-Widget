using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace SoundMixerWidget.Models
{
    public class AudioSessionInfo : INotifyPropertyChanged
    {
        private string _displayName = string.Empty;
        private int _volumePercent = 100;
        private bool _isMuted;
        private float _peakLevel;
        private bool _isActive;
        private ImageSource? _appIcon;

        public string SessionId { get; set; } = string.Empty;
        public int ProcessId { get; set; }
        public string ProcessName { get; set; } = string.Empty;
        public bool IsSystemSounds { get; set; }

        public string DisplayName
        {
            get => _displayName;
            set { if (_displayName != value) { _displayName = value; OnPropertyChanged(); } }
        }

        public int VolumePercent
        {
            get => _volumePercent;
            set
            {
                int clamped = Math.Clamp(value, 0, 100);
                if (_volumePercent != clamped)
                {
                    _volumePercent = clamped;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(VolumeGlyph));
                    OnPropertyChanged(nameof(VolumePercentText));
                }
            }
        }

        public bool IsMuted
        {
            get => _isMuted;
            set
            {
                if (_isMuted != value)
                {
                    _isMuted = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(VolumeGlyph));
                    OnPropertyChanged(nameof(MuteTooltip));
                }
            }
        }

        public float PeakLevel
        {
            get => _peakLevel;
            set
            {
                float clamped = Math.Clamp(value, 0f, 1f);
                if (Math.Abs(_peakLevel - clamped) > 0.008f)
                {
                    _peakLevel = clamped;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsActive
        {
            get => _isActive;
            set
            {
                if (_isActive != value)
                {
                    _isActive = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CardOpacity));
                }
            }
        }

        public ImageSource? AppIcon
        {
            get => _appIcon;
            set
            {
                if (_appIcon != value)
                {
                    _appIcon = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasAppIcon));
                }
            }
        }

        public bool HasAppIcon => _appIcon != null;
        public string VolumePercentText => $"{VolumePercent}%";
        public double CardOpacity => IsActive || IsSystemSounds ? 1.0 : 0.72;
        public string MuteTooltip => IsMuted ? "Ativar som" : "Silenciar";

        /// <summary>
        /// Native Windows 11 Segoe Fluent Icons / Segoe MDL2 Assets volume glyphs.
        /// </summary>
        public string VolumeGlyph
        {
            get
            {
                if (IsMuted) return "\uE74F";        // Mute
                if (VolumePercent == 0) return "\uE992"; // Volume0
                if (VolumePercent <= 33) return "\uE993"; // Volume1
                if (VolumePercent <= 66) return "\uE994"; // Volume2
                return "\uE995";                     // Volume3
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
