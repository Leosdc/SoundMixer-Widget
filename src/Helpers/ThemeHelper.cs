using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace SoundMixerWidget.Helpers
{
    /// <summary>
    /// Reads Windows 11 Light/Dark theme and exact AccentPalette from the registry,
    /// applying official WinUI 3 Fluent Design tokens across the application.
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
            catch (Exception ex)
            {
                AppLogger.Log($"IsSystemDarkTheme fallback: {ex.Message}");
            }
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
            catch (Exception ex)
            {
                AppLogger.Log($"IsTaskbarDarkTheme fallback: {ex.Message}");
            }
            return true;
        }

        /// <summary>
        /// Reads the official Windows 11 AccentPalette (Light3, Light2, Light1, Base, Dark1, Dark2, Dark3)
        /// from HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent.
        /// Dark mode uses SystemAccentColorLight2; Light mode uses SystemAccentColorDark1.
        /// </summary>
        public static (Color Accent, Color AccentHover, Color AccentPressed) GetWindowsAccentColors(bool isDark)
        {
            try
            {
                using var explorerKey = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", false);
                if (explorerKey?.GetValue("AccentPalette") is byte[] palette && palette.Length >= 28)
                {
                    // Palette layout (4 bytes RGBA per slot):
                    // 0: Light3, 1: Light2, 2: Light1, 3: Base, 4: Dark1, 5: Dark2, 6: Dark3
                    Color ReadSlot(int slot)
                    {
                        int o = slot * 4;
                        return Color.FromRgb(palette[o], palette[o + 1], palette[o + 2]);
                    }

                    if (isDark)
                    {
                        var primary = ReadSlot(1); // SystemAccentColorLight2
                        var hover = Color.FromArgb(230, primary.R, primary.G, primary.B);
                        var pressed = Color.FromArgb(204, primary.R, primary.G, primary.B);
                        return (primary, hover, pressed);
                    }
                    else
                    {
                        var primary = ReadSlot(4); // SystemAccentColorDark1
                        var hover = Color.FromArgb(230, primary.R, primary.G, primary.B);
                        var pressed = Color.FromArgb(204, primary.R, primary.G, primary.B);
                        return (primary, hover, pressed);
                    }
                }

                // Fallback to DWM AccentColor DWORD (ABGR)
                using var dwmKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM", false);
                if (dwmKey?.GetValue("AccentColor") is int abgr)
                {
                    byte r = (byte)(abgr & 0xFF);
                    byte g = (byte)((abgr >> 8) & 0xFF);
                    byte b = (byte)((abgr >> 16) & 0xFF);
                    var baseColor = Color.FromRgb(r, g, b);
                    var adjusted = isDark ? LightenForDarkTheme(baseColor) : DarkenForLightTheme(baseColor);
                    return (
                        adjusted,
                        Color.FromArgb(230, adjusted.R, adjusted.G, adjusted.B),
                        Color.FromArgb(204, adjusted.R, adjusted.G, adjusted.B));
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log($"GetWindowsAccentColors fallback: {ex.Message}");
            }

            // Official Windows 11 Default Fluent Blue
            var fallback = isDark ? Color.FromRgb(96, 205, 255) : Color.FromRgb(0, 95, 184);
            return (
                fallback,
                Color.FromArgb(230, fallback.R, fallback.G, fallback.B),
                Color.FromArgb(204, fallback.R, fallback.G, fallback.B));
        }

        private static Color LightenForDarkTheme(Color c)
        {
            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
            if (lum >= 0.55) return c;
            const double factor = 0.42;
            return Color.FromRgb(
                (byte)Math.Min(255, c.R + (255 - c.R) * factor),
                (byte)Math.Min(255, c.G + (255 - c.G) * factor),
                (byte)Math.Min(255, c.B + (255 - c.B) * factor));
        }

        private static Color DarkenForLightTheme(Color c)
        {
            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
            if (lum <= 0.50) return c;
            const double factor = 0.72;
            return Color.FromRgb((byte)(c.R * factor), (byte)(c.G * factor), (byte)(c.B * factor));
        }

        public static void ApplyFluentTheme(
            ResourceDictionary resources,
            bool isDark,
            bool useNativeBackdrop = true,
            double surfaceOpacity = 1.0)
        {
            var (accent, accentHover, accentPressed) = GetWindowsAccentColors(isDark);
            double clampedOpacity = Math.Clamp(surfaceOpacity, 0.5, 1.0);

            // Compute accent foreground contrast (black on bright accent, white on dark accent)
            double accentLum = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255.0;
            var accentFg = accentLum >= 0.52 ? Color.FromRgb(0, 0, 0) : Color.FromRgb(255, 255, 255);

            if (isDark)
            {
                // Surface tint: subtle overlay when DWM Acrylic/Mica is active so native blur shines through; solid #202020 otherwise
                byte surfAlpha = useNativeBackdrop
                    ? (byte)Math.Clamp((clampedOpacity - 0.5) * 2.0 * 48, 1, 56)
                    : (byte)255;

                resources["Win11SurfaceBg"] = new SolidColorBrush(Color.FromArgb(surfAlpha, 32, 32, 32));
                resources["Win11FooterBg"] = new SolidColorBrush(Color.FromArgb(useNativeBackdrop ? (byte)42 : (byte)255, 24, 24, 24));
                resources["Win11CardBg"] = new SolidColorBrush(Color.FromArgb(14, 255, 255, 255));          // CardBackgroundFillColorDefault (5.5%)
                resources["Win11CardHoverBg"] = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255));     // SubtleFillColorSecondary
                resources["Win11SurfaceBorder"] = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));   // SurfaceStrokeColorFlyout
                resources["Win11CardBorder"] = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));      // CardStrokeColorDefault
                resources["Win11Divider"] = new SolidColorBrush(Color.FromArgb(21, 255, 255, 255));         // DividerStrokeColorDefault (~8%)

                resources["Win11TextPrimary"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));          // TextFillColorPrimary
                resources["Win11TextSecondary"] = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255));  // TextFillColorSecondary (78%)
                resources["Win11TextMuted"] = new SolidColorBrush(Color.FromArgb(139, 255, 255, 255));      // TextFillColorTertiary (54%)

                resources["Win11ControlBg"] = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255));       // ControlFillColorDefault (6.05%)
                resources["Win11ControlHover"] = new SolidColorBrush(Color.FromArgb(21, 255, 255, 255));    // ControlFillColorSecondary (8.37%)
                resources["Win11ControlPressed"] = new SolidColorBrush(Color.FromArgb(8, 255, 255, 255));   // ControlFillColorTertiary (3.26%)
                resources["Win11SubtleHover"] = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255));     // SubtleFillColorSecondary
                resources["Win11SubtlePressed"] = new SolidColorBrush(Color.FromArgb(11, 255, 255, 255));   // SubtleFillColorTertiary

                // Official WinUI 3 ControlElevationBorderBrush (top highlight in Dark mode)
                var elevationBorder = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                elevationBorder.GradientStops.Add(new GradientStop(Color.FromArgb(24, 255, 255, 255), 0.0));
                elevationBorder.GradientStops.Add(new GradientStop(Color.FromArgb(18, 255, 255, 255), 0.15));
                elevationBorder.GradientStops.Add(new GradientStop(Color.FromArgb(18, 255, 255, 255), 1.0));
                elevationBorder.Freeze();
                resources["Win11ControlBorder"] = elevationBorder;

                resources["Win11SliderTrack"] = new SolidColorBrush(Color.FromArgb(139, 255, 255, 255));    // ControlStrongStrokeColorDefault
                resources["Win11SliderTrackBg"] = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255));  // Unfilled track
                resources["Win11SliderMutedTrack"] = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255));
                resources["Win11SliderThumbOuter"] = new SolidColorBrush(Color.FromRgb(69, 69, 69));        // #454545 Win11 Dark Thumb
                resources["Win11SliderThumbBorder"] = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
                resources["Win11PeakBg"] = new SolidColorBrush(Color.FromArgb(130, accent.R, accent.G, accent.B));

                resources["Win11Accent"] = new SolidColorBrush(accent);
                resources["Win11AccentHover"] = new SolidColorBrush(accentHover);
                resources["Win11AccentPressed"] = new SolidColorBrush(accentPressed);
                resources["Win11AccentForeground"] = new SolidColorBrush(accentFg);
                resources["Win11AccentTint"] = new SolidColorBrush(Color.FromArgb(30, accent.R, accent.G, accent.B));
                resources["Win11ComboPopupBg"] = new SolidColorBrush(Color.FromRgb(44, 44, 44));            // AcrylicInAppFillColorDefaultFallback
                resources["Win11TooltipBg"] = new SolidColorBrush(Color.FromRgb(44, 44, 44));
                resources["Win11ScrollThumb"] = new SolidColorBrush(Color.FromArgb(138, 255, 255, 255));
            }
            else
            {
                byte surfAlpha = useNativeBackdrop
                    ? (byte)Math.Clamp((clampedOpacity - 0.5) * 2.0 * 60, 1, 70)
                    : (byte)255;

                resources["Win11SurfaceBg"] = new SolidColorBrush(Color.FromArgb(surfAlpha, 243, 243, 243));
                resources["Win11FooterBg"] = new SolidColorBrush(Color.FromArgb(useNativeBackdrop ? (byte)20 : (byte)255, 234, 234, 234));
                resources["Win11CardBg"] = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255));         // CardBackgroundFillColorDefault (70% white)
                resources["Win11CardHoverBg"] = new SolidColorBrush(Color.FromArgb(14, 0, 0, 0));
                resources["Win11SurfaceBorder"] = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));
                resources["Win11CardBorder"] = new SolidColorBrush(Color.FromArgb(15, 0, 0, 0));
                resources["Win11Divider"] = new SolidColorBrush(Color.FromArgb(15, 0, 0, 0));               // DividerStrokeColorDefault (~6%)

                resources["Win11TextPrimary"] = new SolidColorBrush(Color.FromArgb(228, 0, 0, 0));          // TextFillColorPrimary (89.5%)
                resources["Win11TextSecondary"] = new SolidColorBrush(Color.FromArgb(158, 0, 0, 0));        // TextFillColorSecondary (60.6%)
                resources["Win11TextMuted"] = new SolidColorBrush(Color.FromArgb(114, 0, 0, 0));            // TextFillColorTertiary (44.6%)

                resources["Win11ControlBg"] = new SolidColorBrush(Color.FromArgb(179, 255, 255, 255));      // ControlFillColorDefault (70%)
                resources["Win11ControlHover"] = new SolidColorBrush(Color.FromArgb(128, 249, 249, 249));   // ControlFillColorSecondary (50%)
                resources["Win11ControlPressed"] = new SolidColorBrush(Color.FromArgb(77, 249, 249, 249));  // ControlFillColorTertiary (30%)
                resources["Win11SubtleHover"] = new SolidColorBrush(Color.FromArgb(10, 0, 0, 0));           // SubtleFillColorSecondary (3.7%)
                resources["Win11SubtlePressed"] = new SolidColorBrush(Color.FromArgb(6, 0, 0, 0));          // SubtleFillColorTertiary (2.4%)

                // Official WinUI 3 ControlElevationBorderBrush (bottom shadow in Light mode)
                var elevationBorder = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                elevationBorder.GradientStops.Add(new GradientStop(Color.FromArgb(15, 0, 0, 0), 0.0));
                elevationBorder.GradientStops.Add(new GradientStop(Color.FromArgb(15, 0, 0, 0), 0.85));
                elevationBorder.GradientStops.Add(new GradientStop(Color.FromArgb(41, 0, 0, 0), 1.0));
                elevationBorder.Freeze();
                resources["Win11ControlBorder"] = elevationBorder;

                resources["Win11SliderTrack"] = new SolidColorBrush(Color.FromArgb(114, 0, 0, 0));
                resources["Win11SliderTrackBg"] = new SolidColorBrush(Color.FromArgb(95, 0, 0, 0));
                resources["Win11SliderMutedTrack"] = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0));
                resources["Win11SliderThumbOuter"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
                resources["Win11SliderThumbBorder"] = new SolidColorBrush(Color.FromArgb(35, 0, 0, 0));
                resources["Win11PeakBg"] = new SolidColorBrush(Color.FromArgb(120, accent.R, accent.G, accent.B));

                resources["Win11Accent"] = new SolidColorBrush(accent);
                resources["Win11AccentHover"] = new SolidColorBrush(accentHover);
                resources["Win11AccentPressed"] = new SolidColorBrush(accentPressed);
                resources["Win11AccentForeground"] = new SolidColorBrush(accentFg);
                resources["Win11AccentTint"] = new SolidColorBrush(Color.FromArgb(24, accent.R, accent.G, accent.B));
                resources["Win11ComboPopupBg"] = new SolidColorBrush(Color.FromRgb(249, 249, 249));
                resources["Win11TooltipBg"] = new SolidColorBrush(Color.FromRgb(252, 252, 252));
                resources["Win11ScrollThumb"] = new SolidColorBrush(Color.FromArgb(114, 0, 0, 0));
            }
        }
    }
}
