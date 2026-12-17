using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace SoundMixerWidget.Models
{
    public class AppSettings
    {
        private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRegistryName = "SoundMixerWidget";

        public double WindowLeft { get; set; } = double.NaN;
        public double WindowTop { get; set; } = double.NaN;
        public bool AlwaysOnTop { get; set; } = false;
        public bool PinToDesktop { get; set; } = false;
        public double Opacity { get; set; } = 0.98;
        public bool AutoStart { get; set; } = false;
        public string ThemeMode { get; set; } = "System"; // "System", "Dark", "Light"
        public string BackdropMode { get; set; } = "Acrylic"; // "Acrylic", "Mica", "Solid"

        public int SettingsVersion { get; set; } = 3;
        public bool ShowInTaskbar { get; set; } = true;
        public bool ShowSystemSounds { get; set; } = true;
        public bool HideInactiveApps { get; set; } = false;
        public bool ShowPeakMeters { get; set; } = true;
        public int ScrollStepPercent { get; set; } = 2;

        private static string SettingsFilePath
        {
            get
            {
                var folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SoundMixerWidget");
                Directory.CreateDirectory(folder);
                return Path.Combine(folder, "settings.json");
            }
        }

        public static AppSettings Load()
        {
            try
            {
                var file = SettingsFilePath;
                if (File.Exists(file))
                {
                    var json = File.ReadAllText(file);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json);
                    if (settings != null)
                    {
                        if (settings.SettingsVersion < 2)
                        {
                            settings.ShowInTaskbar = true;
                            settings.SettingsVersion = 2;
                            settings.Save();
                        }
                        if (settings.SettingsVersion < 3)
                        {
                            settings.AlwaysOnTop = false;
                            settings.SettingsVersion = 3;
                            settings.Save();
                        }
                        settings.SyncAutoStartWithRegistry();
                        return settings;
                    }
                }
            }
            catch { }

            var defaults = new AppSettings();
            defaults.SyncAutoStartWithRegistry();
            return defaults;
        }

        public void Save()
        {
            try
            {
                var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SettingsFilePath, json);
            }
            catch { }
        }

        public void SetAutoStart(bool enable, string executablePath)
        {
            AutoStart = enable;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, true);
                if (key != null)
                {
                    if (enable)
                    {
                        key.SetValue(AppRegistryName, $"\"{executablePath}\"");
                    }
                    else
                    {
                        key.DeleteValue(AppRegistryName, false);
                    }
                }
            }
            catch { }
            Save();
        }

        private void SyncAutoStartWithRegistry()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, false);
                if (key != null)
                {
                    AutoStart = key.GetValue(AppRegistryName) != null;
                }
            }
            catch { }
        }
    }
}
