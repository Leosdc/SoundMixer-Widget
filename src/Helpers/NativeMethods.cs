using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace SoundMixerWidget.Helpers
{
    public static class NativeMethods
    {
        public const int WM_NCLBUTTONDOWN = 0xA1;
        public const int HT_CAPTION = 0x2;
        public const int WM_SETTINGCHANGE = 0x001A;
        public const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        public const int SM_CXSMICON = 49;
        public const int SM_CYSMICON = 50;

        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        public const uint WINEVENT_OUTOFCONTEXT = 0;
        public const uint GA_ROOT = 2;

        // DWM Windows 11 Native Visual Attributes
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWA_BORDER_COLOR = 34;
        public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

        public const int DWMWCP_DEFAULT = 0;
        public const int DWMWCP_DONOTROUND = 1;
        public const int DWMWCP_ROUND = 2;
        public const int DWMWCP_ROUNDSMALL = 3;

        public const int DWMSBT_AUTO = 0;
        public const int DWMSBT_NONE = 1;
        public const int DWMSBT_MAINWINDOW = 2;       // Mica
        public const int DWMSBT_TRANSIENTWINDOW = 3;  // Acrylic (Quick Settings / Volume Mixer)
        public const int DWMSBT_TABBEDWINDOW = 4;     // Mica Alt

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS
        {
            public int LeftWidth;
            public int RightWidth;
            public int TopHeight;
            public int BottomHeight;
        }

        [DllImport("dwmapi.dll")]
        public static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

        /// <summary>
        /// Applies native Windows 11 DWM backdrop (Acrylic/Mica), rounded corners (8px),
        /// immersive dark/light mode, and native drop shadow.
        /// Returns true if DWM system backdrop succeeded.
        /// </summary>
        public static bool ApplyWindows11Backdrop(IntPtr hwnd, bool isDark, string backdropMode)
        {
            if (hwnd == IntPtr.Zero) return false;

            try
            {
                // 1. Extend glass frame into entire client area so DWM renders backdrop behind WPF
                var margins = new MARGINS { LeftWidth = -1, RightWidth = -1, TopHeight = -1, BottomHeight = -1 };
                DwmExtendFrameIntoClientArea(hwnd, ref margins);

                // 2. Immersive Dark/Light Mode for DWM backdrop tint & native border
                int darkValue = isDark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkValue, sizeof(int));

                // 3. Native Windows 11 rounded corners (8px) + hardware-accelerated shadow
                int cornerPref = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

                // 4. Native Windows 11 System Backdrop (Acrylic = TransientWindow, Mica = MainWindow)
                int backdropType = backdropMode switch
                {
                    "Mica" => DWMSBT_MAINWINDOW,
                    "MicaAlt" => DWMSBT_TABBEDWINDOW,
                    "Solid" => DWMSBT_NONE,
                    _ => DWMSBT_TRANSIENTWINDOW // Default: Acrylic (identical to Win11 Quick Settings / Volume Mixer)
                };

                int hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdropType, sizeof(int));
                return hr == 0 && backdropType != DWMSBT_NONE;
            }
            catch (Exception ex)
            {
                AppLogger.Log($"ApplyWindows11Backdrop error: {ex.Message}");
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
            public int Width => Right - Left;
            public int Height => Bottom - Top;
        }

        public delegate void WinEventDelegate(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        public static int GetWindowLong(IntPtr hWnd, int nIndex)
        {
            return IntPtr.Size == 8
                ? (int)GetWindowLongPtr64(hWnd, nIndex).ToInt64()
                : GetWindowLong32(hWnd, nIndex);
        }

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        public static int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong)
        {
            return IntPtr.Size == 8
                ? (int)SetWindowLongPtr64(hWnd, nIndex, new IntPtr(dwNewLong)).ToInt64()
                : SetWindowLong32(hWnd, nIndex, dwNewLong);
        }

        [DllImport("user32.dll")]
        public static extern IntPtr SetWinEventHook(
            uint eventMin,
            uint eventMax,
            IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc,
            uint idProcess,
            uint idThread,
            uint dwFlags);

        [DllImport("user32.dll")]
        public static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

        [DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT Point);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern uint ExtractIconEx(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);

        public static void DragWindow(Window window)
        {
            var helper = new WindowInteropHelper(window);
            ReleaseCapture();
            SendMessage(helper.Handle, WM_NCLBUTTONDOWN, (IntPtr)HT_CAPTION, IntPtr.Zero);
        }

        public static void SetPinToDesktop(Window window, bool pin)
        {
            var helper = new WindowInteropHelper(window);
            if (pin)
            {
                window.Topmost = false;
                SetWindowPos(helper.Handle, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            else
            {
                SetWindowPos(helper.Handle, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }

        public static void SetAlwaysOnTop(Window window, bool alwaysOnTop)
        {
            var helper = new WindowInteropHelper(window);
            if (alwaysOnTop)
            {
                window.Topmost = true;
                SetWindowPos(helper.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            else
            {
                window.Topmost = false;
                SetWindowPos(helper.Handle, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }

        public static bool IsForegroundWindowFullscreen(IntPtr selfHwnd = default)
        {
            var widgetScreen = System.Windows.Forms.Screen.PrimaryScreen ?? System.Windows.Forms.Screen.AllScreens[0];
            if (widgetScreen == null) return false;
            var bounds = widgetScreen.Bounds;
            const int tolerance = 4;

            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != selfHwnd)
            {
                GetWindowThreadProcessId(fg, out uint pid);
                if (pid != (uint)Environment.ProcessId)
                {
                    IntPtr rootFg = GetAncestor(fg, GA_ROOT);
                    if (rootFg == IntPtr.Zero) rootFg = fg;

                    if (IsWindowCoveringScreen(rootFg, bounds, tolerance))
                    {
                        return true;
                    }
                }
            }

            var centerPoint = new POINT
            {
                X = bounds.Left + bounds.Width / 2,
                Y = bounds.Top + bounds.Height / 2
            };
            IntPtr centerHwnd = WindowFromPoint(centerPoint);
            if (centerHwnd != IntPtr.Zero && centerHwnd != selfHwnd)
            {
                GetWindowThreadProcessId(centerHwnd, out uint pid);
                if (pid != (uint)Environment.ProcessId)
                {
                    IntPtr rootCenter = GetAncestor(centerHwnd, GA_ROOT);
                    if (rootCenter == IntPtr.Zero) rootCenter = centerHwnd;

                    if (IsWindowCoveringScreen(rootCenter, bounds, tolerance))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsWindowCoveringScreen(IntPtr hwnd, System.Drawing.Rectangle bounds, int tolerance)
        {
            var sbClass = new StringBuilder(256);
            GetClassName(hwnd, sbClass, 256);
            string className = sbClass.ToString();

            if (className == "Progman" ||
                className == "WorkerW" ||
                className == "Shell_TrayWnd" ||
                className == "Shell_SecondaryTrayWnd" ||
                className == "Windows.UI.Core.CoreWindow" ||
                className == "XamlExplorerHostIslandWindow" ||
                className == "TopLevelWindowForOverflowXamlIsland" ||
                className == "NotifyIconOverflowWindow" ||
                className == "Windows.Internal.Shell.TabProxyWindow" ||
                className == "DV2ControlHost" ||
                className == "EdgeUiInputTopWndClass")
            {
                return false;
            }

            if (!GetWindowRect(hwnd, out var rect))
            {
                return false;
            }

            return (rect.Left <= bounds.Left + tolerance) &&
                   (rect.Top <= bounds.Top + tolerance) &&
                   (rect.Right >= bounds.Right - tolerance) &&
                   (rect.Bottom >= bounds.Bottom - tolerance);
        }
    }
}
