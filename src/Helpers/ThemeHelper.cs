using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Color = System.Windows.Media.Color;

namespace SoundMixerWidget.Helpers
{
    /// <summary>
    /// Reads Windows 11 Light/Dark theme and real DWM Accent Color, and updates
    /// dynamic Fluent Design brushes across the entire application.
    /// </summary>
    public static class ThemeHelper
    {
        public static bool IsSystemDarkTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false);
                if (key != null)
                {
                    var appsVal = key.GetValue("AppsUseLightTheme");
                    if (appsVal is int a) return a == 0;

                    var sysVal = key.GetValue("SystemUsesLightTheme");
                    if (sysVal is int s) return s == 0;
                }
            }
            catch { }
            return true;
        }

        public static bool IsTaskbarDarkTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false);
                if (key != null)
                {
                    var sysVal = key.GetValue("SystemUsesLightTheme");
                    if (sysVal is int s) return s == 0;
                }
            }
            catch { }
            return true;
        }

        /// <summary>
        /// Reads the active Windows 11 Accent Color from DWM registry.
        /// Falls back to official Windows 11 Fluent Blue (#60CDFF dark / #005FB8 light).
        /// </summary>
        public static Color GetWindowsAccentColor(bool isDark)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM", false);
                if (key != null)
                {
                    // AccentColor is stored as ABGR DWORD
                    var val = key.GetValue("AccentColor");
                    if (val is int abgr)
                    {
                        byte r = (byte)(abgr & 0xFF);
                        byte g = (byte)((abgr >> 8) & 0xFF);
                        byte b = (byte)((abgr >> 16) & 0xFF);
                        var baseColor = Color.FromRgb(r, g, b);
                        return isDark ? LightenForDarkTheme(baseColor) : DarkenForLightTheme(baseColor);
                    }
                }
            }
            catch { }

            return isDark ? Color.FromRgb(96, 205, 255) : Color.FromRgb(0, 95, 184);
        }

        private static Color LightenForDarkTheme(Color c)
        {
            // Ensure high contrast on dark surfaces like Windows 11 SystemAccentColorLight2
            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
            if (lum >= 0.55) return c;
            double factor = 0.42;
            byte r = (byte)Math.Min(255, c.R + (255 - c.R) * factor);
            byte g = (byte)Math.Min(255, c.G + (255 - c.G) * factor);
            byte b = (byte)Math.Min(255, c.B + (255 - c.B) * factor);
            return Color.FromRgb(r, g, b);
        }

        private static Color DarkenForLightTheme(Color c)
        {
            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
            if (lum <= 0.50) return c;
            double factor = 0.72;
            return Color.FromRgb((byte)(c.R * factor), (byte)(c.G * factor), (byte)(c.B * factor));
        }

        public static void ApplyFluentTheme(ResourceDictionary resources, bool isDark)
        {
            var accent = GetWindowsAccentColor(isDark);
            var accentHover = isDark
                ? Color.FromRgb((byte)Math.Min(255, accent.R + 18), (byte)Math.Min(255, accent.G + 18), (byte)Math.Min(255, accent.B + 18))
                : Color.FromRgb((byte)(accent.R * 0.9), (byte)(accent.G * 0.9), (byte)(accent.B * 0.9));

            if (isDark)
            {
                // Official Windows 11 Dark Mode Fluent Design Tokens (Quick Settings / Volume Mixer)
                resources["Win11SurfaceBg"] = new SolidColorBrush(Color.FromRgb(32, 32, 32));         // #202020 Acrylic/Mica base
                resources["Win11FlyoutBg"] = new SolidColorBrush(Color.FromRgb(36, 36, 36));          // #242424 Quick Settings flyout
                resources["Win11HeaderBg"] = new SolidColorBrush(Color.FromRgb(44, 44, 44));          // #2C2C2C Header/Footer bar
                resources["Win11CardBg"] = new SolidColorBrush(Color.FromRgb(43, 43, 43));            // #2B2B2B CardFillColorDefault
                resources["Win11CardHoverBg"] = new SolidColorBrush(Color.FromRgb(53, 53, 53));       // #353535 Hover state
                resources["Win11SurfaceBorder"] = new SolidColorBrush(Color.FromRgb(64, 64, 64));     // #404040 SurfaceStrokeColorFlyout
                resources["Win11CardBorder"] = new SolidColorBrush(Color.FromRgb(56, 56, 56));        // #383838 CardStrokeColorDefault
                resources["Win11Divider"] = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));   // DividerStrokeColorDefault

                resources["Win11TextPrimary"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));    // TextFillColorPrimary
                resources["Win11TextSecondary"] = new SolidColorBrush(Color.FromRgb(206, 206, 206));  // TextFillColorSecondary
                resources["Win11TextMuted"] = new SolidColorBrush(Color.FromRgb(154, 154, 154));      // TextFillColorTertiary

                resources["Win11ControlBg"] = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255)); // ControlFillColorDefault
                resources["Win11ControlHover"] = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
                resources["Win11ControlPressed"] = new SolidColorBrush(Color.FromArgb(12, 255, 255, 255));
                resources["Win11ControlBorder"] = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));

                resources["Win11SliderTrack"] = new SolidColorBrush(Color.FromRgb(154, 154, 154));    // Subtle Windows 11 track
                resources["Win11SliderTrackBg"] = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));
                resources["Win11SliderThumbOuter"] = new SolidColorBrush(Color.FromRgb(69, 69, 69));  // #454545 Win11 Dark Thumb ring
                resources["Win11SliderThumbBorder"] = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
                resources["Win11PeakBg"] = new SolidColorBrush(Color.FromArgb(90, accent.R, accent.G, accent.B));

                resources["Win11Accent"] = new SolidColorBrush(accent);
                resources["Win11AccentHover"] = new SolidColorBrush(accentHover);
                resources["Win11AccentForeground"] = new SolidColorBrush(Color.FromRgb(0, 0, 0));
                resources["Win11AccentTint"] = new SolidColorBrush(Color.FromArgb(32, accent.R, accent.G, accent.B));
                resources["Win11ComboPopupBg"] = new SolidColorBrush(Color.FromRgb(44, 44, 44));
            }
            else
            {
                // Official Windows 11 Light Mode Fluent Design Tokens
                resources["Win11SurfaceBg"] = new SolidColorBrush(Color.FromRgb(243, 243, 243));      // #F3F3F3
                resources["Win11FlyoutBg"] = new SolidColorBrush(Color.FromRgb(249, 249, 249));       // #F9F9F9
                resources["Win11HeaderBg"] = new SolidColorBrush(Color.FromRgb(238, 238, 238));       // #EEEEEE
                resources["Win11CardBg"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));         // #FFFFFF
                resources["Win11CardHoverBg"] = new SolidColorBrush(Color.FromRgb(245, 245, 245));    // #F5F5F5
                resources["Win11SurfaceBorder"] = new SolidColorBrush(Color.FromRgb(210, 210, 210));  // #D2D2D2
                resources["Win11CardBorder"] = new SolidColorBrush(Color.FromRgb(229, 229, 229));     // #E5E5E5
                resources["Win11Divider"] = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));

                resources["Win11TextPrimary"] = new SolidColorBrush(Color.FromRgb(26, 26, 26));       // #1A1A1A
                resources["Win11TextSecondary"] = new SolidColorBrush(Color.FromRgb(92, 92, 92));     // #5C5C5C
                resources["Win11TextMuted"] = new SolidColorBrush(Color.FromRgb(122, 122, 122));      // #7A7A7A

                resources["Win11ControlBg"] = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255));
                resources["Win11ControlHover"] = new SolidColorBrush(Color.FromArgb(18, 0, 0, 0));
                resources["Win11ControlPressed"] = new SolidColorBrush(Color.FromArgb(10, 0, 0, 0));
                resources["Win11ControlBorder"] = new SolidColorBrush(Color.FromArgb(28, 0, 0, 0));

                resources["Win11SliderTrack"] = new SolidColorBrush(Color.FromRgb(138, 138, 138));
                resources["Win11SliderTrackBg"] = new SolidColorBrush(Color.FromArgb(65, 0, 0, 0));
                resources["Win11SliderThumbOuter"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
                resources["Win11SliderThumbBorder"] = new SolidColorBrush(Color.FromArgb(45, 0, 0, 0));
                resources["Win11PeakBg"] = new SolidColorBrush(Color.FromArgb(80, accent.R, accent.G, accent.B));

                resources["Win11Accent"] = new SolidColorBrush(accent);
                resources["Win11AccentHover"] = new SolidColorBrush(accentHover);
                resources["Win11AccentForeground"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
                resources["Win11AccentTint"] = new SolidColorBrush(Color.FromArgb(24, accent.R, accent.G, accent.B));
                resources["Win11ComboPopupBg"] = new SolidColorBrush(Color.FromRgb(249, 249, 249));
            }
        }
    }
}
