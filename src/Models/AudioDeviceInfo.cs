namespace SoundMixerWidget.Models
{
    public class AudioDeviceInfo
    {
        public string Id { get; set; } = string.Empty;
        public string FriendlyName { get; set; } = string.Empty;
        public bool IsDefault { get; set; }

        public string DeviceIconGlyph
        {
            get
            {
                var upper = FriendlyName.ToUpperInvariant();
                if (upper.Contains("HEADPHONE") || upper.Contains("HEADSET") || upper.Contains("FONE") ||
                    upper.Contains("EARPHONE") || upper.Contains("AIRPOD") || upper.Contains("PRO X") ||
                    upper.Contains("G733") || upper.Contains("G535") || upper.Contains("G435") ||
                    upper.Contains("HYPERX") || upper.Contains("STEELSERIES") || upper.Contains("RAZER"))
                {
                    return "\uE7F6"; // Headphones (Segoe Fluent Icons)
                }
                if (upper.Contains("HDMI") || upper.Contains("DISPLAY") || upper.Contains("MONITOR") ||
                    upper.Contains("NVIDIA") || upper.Contains("AMD") || upper.Contains("TV"))
                {
                    return "\uE7F4"; // TVMonitor
                }
                return "\uE7F5"; // Speakers
            }
        }

        public override string ToString() => FriendlyName;
    }
}
