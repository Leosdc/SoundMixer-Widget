using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using SoundMixerWidget.Helpers;
using SoundMixerWidget.Models;
using SoundMixerWidget.Services;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using Slider = System.Windows.Controls.Slider;

namespace SoundMixerWidget
{
    public partial class MainWindow : Window
    {
        private readonly AudioMixerService _service = new();
        private readonly System.Windows.Threading.DispatcherTimer _saveLocationTimer;
        private AppSettings _settings = new();
        private TrayManager? _trayManager;

        private bool _isInitialized;
        private bool _isExplicitExit;
        private bool _isSettingsOpen;
        private bool _suppressUiEvents;

        public MainWindow()
        {
            InitializeComponent();
            _saveLocationTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(400)
            };
            _saveLocationTimer.Tick += (_, _) =>
            {
                _saveLocationTimer.Stop();
                _settings.Save();
            };
            InitializeWidget();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var source = (HwndSource?)PresentationSource.FromVisual(this);
            if (source != null)
            {
                if (source.CompositionTarget != null)
                {
                    source.CompositionTarget.BackgroundColor = Colors.Transparent;
                }
                source.AddHook(WndProc);
            }

            ApplyTheme(_settings.ThemeMode);
            ApplyWindowTaskbarStyle();
            ApplyWindowLayering();
            _service.SetUiExpanded(true);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_SETTINGCHANGE || msg == NativeMethods.WM_DWMCOLORIZATIONCOLORCHANGED)
            {
                Dispatcher.BeginInvoke(() => ApplyTheme(_settings.ThemeMode));
            }
            return IntPtr.Zero;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized)
            {
                InitializeWidget();
            }
            ApplyTheme(_settings.ThemeMode);
        }

        private void InitializeWidget()
        {
            if (_isInitialized) return;
            _isInitialized = true;
            _suppressUiEvents = true;

            try
            {
                _settings = AppSettings.Load();
                SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

                // Bind Audio Service
                DataContext = _service;
                SessionsList.ItemsSource = _service.Sessions;
                _service.Sessions.CollectionChanged += OnSessionsCollectionChanged;
                CmbOutputDevice.ItemsSource = _service.Devices;
                _service.DevicesChanged += SyncSelectedDevice;
                _service.Configure(_settings.ShowSystemSounds, _settings.HideInactiveApps, _settings.ShowPeakMeters);

                // Populate Settings UI
                if (_settings.ThemeMode == "Light") RadioThemeLight.IsChecked = true;
                else if (_settings.ThemeMode == "Dark") RadioThemeDark.IsChecked = true;
                else RadioThemeSystem.IsChecked = true;

                if (_settings.BackdropMode == "Mica") RadioBackdropMica.IsChecked = true;
                else if (_settings.BackdropMode == "Solid") RadioBackdropSolid.IsChecked = true;
                else RadioBackdropAcrylic.IsChecked = true;

                ChkAutoStart.IsChecked = _settings.AutoStart;
                ChkShowInTaskbar.IsChecked = _settings.ShowInTaskbar;
                ChkShowSystemSounds.IsChecked = _settings.ShowSystemSounds;
                ChkHideInactiveApps.IsChecked = _settings.HideInactiveApps;
                ChkShowPeakMeters.IsChecked = _settings.ShowPeakMeters;
                ChkAlwaysOnTop.IsChecked = _settings.AlwaysOnTop;
                ChkPinToDesktop.IsChecked = _settings.PinToDesktop;

                int opPct = (int)Math.Round(Math.Clamp(_settings.Opacity, 0.5, 1.0) * 100);
                SliderOpacity.Value = opPct;
                TxtOpacityValue.Text = $"{opPct}%";

                ShowInTaskbar = _settings.ShowInTaskbar;
                UpdateQuickPinVisual();

                // Apply Windows 11 Theme + DWM Backdrop
                ApplyTheme(_settings.ThemeMode);

                // Position window
                if (!double.IsNaN(_settings.WindowLeft) && !double.IsNaN(_settings.WindowTop))
                {
                    bool onValidScreen = false;
                    foreach (var s in System.Windows.Forms.Screen.AllScreens)
                    {
                        if (s.Bounds.Contains((int)_settings.WindowLeft + 40, (int)_settings.WindowTop + 40))
                        {
                            onValidScreen = true;
                            break;
                        }
                    }

                    if (onValidScreen)
                    {
                        Left = _settings.WindowLeft;
                        Top = _settings.WindowTop;
                    }
                    else
                    {
                        SetDefaultPosition();
                    }
                }
                else
                {
                    SetDefaultPosition();
                }

                // Setup discreet System Tray Icon for quick hide/show/settings/exit
                _trayManager = new TrayManager(
                    _service,
                    _settings,
                    onToggleWindow: ToggleWindowVisibility,
                    onOpenSettings: () => OpenMainWindow(openSettings: true),
                    onExit: ExitApplication);

                // Start Audio Engine
                _service.Start();
                SyncSelectedDevice();
                UpdateEmptySessionsState();
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void OnSessionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            UpdateEmptySessionsState();
        }

        private void UpdateEmptySessionsState()
        {
            TxtEmptySessions.Visibility = _service.Sessions.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void SetDefaultPosition()
        {
            Left = SystemParameters.WorkArea.Right - Width - 16;
            Top = Math.Max(40, SystemParameters.WorkArea.Bottom - 460);
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color)
            {
                Dispatcher.BeginInvoke(() => ApplyTheme(_settings.ThemeMode));
            }
        }

        public void ApplyTheme(string mode)
        {
            bool isDark = mode switch
            {
                "Dark" => true,
                "Light" => false,
                _ => ThemeHelper.IsSystemDarkTheme()
            };

            var hwnd = new WindowInteropHelper(this).Handle;
            bool backdropApplied = hwnd != IntPtr.Zero &&
                                   NativeMethods.ApplyWindows11Backdrop(hwnd, isDark, _settings.BackdropMode);

            ThemeHelper.ApplyFluentTheme(
                Application.Current.Resources,
                isDark,
                useNativeBackdrop: backdropApplied,
                surfaceOpacity: _settings.Opacity);

            UpdateQuickPinVisual();
            _trayManager?.UpdateTheme(isDark);
            _trayManager?.UpdateTrayIcon();
        }

        private void UpdateQuickPinVisual()
        {
            if (TxtQuickPinGlyph == null || BtnQuickPin == null) return;

            bool pinned = _settings.AlwaysOnTop;
            TxtQuickPinGlyph.Text = pinned ? "\uE840" : "\uE718"; // Pinned vs Pin
            TxtQuickPinGlyph.Foreground = pinned
                ? (System.Windows.Media.Brush)Application.Current.Resources["Win11Accent"]
                : (System.Windows.Media.Brush)Application.Current.Resources["Win11TextSecondary"];
            BtnQuickPin.ToolTip = pinned ? "Desafixar do topo" : "Sempre no topo";
        }

        private void ApplyWindowTaskbarStyle()
        {
            ShowInTaskbar = _settings.ShowInTaskbar;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            if (_settings.ShowInTaskbar)
            {
                exStyle &= ~NativeMethods.WS_EX_TOOLWINDOW;
            }
            else
            {
                exStyle |= NativeMethods.WS_EX_TOOLWINDOW;
            }
            NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);
        }

        public void HideToTray()
        {
            Visibility = Visibility.Hidden;
            _service.SetUiExpanded(false);
        }

        public void ToggleWindowVisibility()
        {
            if (IsVisible && Visibility == Visibility.Visible && WindowState != WindowState.Minimized)
            {
                if (_settings.ShowInTaskbar)
                    WindowState = WindowState.Minimized;
                else
                    HideToTray();
            }
            else
            {
                OpenMainWindow(openSettings: false);
            }
        }

        public void OpenMainWindow(bool openSettings)
        {
            SetSettingsView(openSettings);
            Visibility = Visibility.Visible;
            Show();
            WindowState = WindowState.Normal;
            Activate();
            ApplyTheme(_settings.ThemeMode);
            ApplyWindowLayering();
            _service.SetUiExpanded(true);
            SyncSelectedDevice();
        }

        private void SetSettingsView(bool showSettings)
        {
            _isSettingsOpen = showSettings;
            MixerViewPanel.Visibility = showSettings ? Visibility.Collapsed : Visibility.Visible;
            SettingsViewPanel.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;
            BtnBack.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;
            BtnToggleSettings.Visibility = showSettings ? Visibility.Collapsed : Visibility.Visible;
            TxtHeaderTitle.Text = showSettings ? "Configurações" : "Mixer de volume";

            // Subtle WinUI 3 entrance fade animation
            FrameworkElement activePanel = showSettings ? SettingsViewPanel : MixerViewPanel;
            var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            activePanel.BeginAnimation(OpacityProperty, fade);
        }

        private void SyncSelectedDevice()
        {
            _suppressUiEvents = true;
            try
            {
                var current = _service.Devices.FirstOrDefault(d => d.IsDefault)
                              ?? _service.Devices.FirstOrDefault();
                if (current != null && CmbOutputDevice.SelectedItem != current)
                {
                    CmbOutputDevice.SelectedItem = current;
                }
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void ApplyWindowLayering()
        {
            if (_settings.PinToDesktop)
            {
                NativeMethods.SetPinToDesktop(this, true);
            }
            else
            {
                NativeMethods.SetAlwaysOnTop(this, _settings.AlwaysOnTop);
            }
        }

        // --- Titlebar & Navigation ---

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                NativeMethods.DragWindow(this);
            }
        }

        private void BtnToggleSettings_Click(object sender, RoutedEventArgs e)
        {
            SetSettingsView(!_isSettingsOpen);
        }

        private void BtnMinimize_Click(object sender, RoutedEventArgs e)
        {
            if (_settings.ShowInTaskbar)
            {
                WindowState = WindowState.Minimized;
            }
            else
            {
                HideToTray();
            }
        }

        private void Window_StateChanged(object? sender, EventArgs e)
        {
            if (!_isInitialized) return;
            if (WindowState == WindowState.Minimized)
            {
                _service.SetUiExpanded(false);
            }
            else if (IsVisible)
            {
                _service.SetUiExpanded(true);
                ApplyWindowLayering();
            }
        }

        private void BtnExit_Click(object sender, RoutedEventArgs e)
        {
            ExitApplication();
        }

        private void BtnWindowsSoundSettings_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:apps-volume") { UseShellExecute = true }); }
            catch (Exception ex) { AppLogger.Log($"Open sound settings error: {ex.Message}"); }
        }

        private void BtnQuickPin_Click(object sender, RoutedEventArgs e)
        {
            _settings.AlwaysOnTop = !_settings.AlwaysOnTop;
            if (_settings.AlwaysOnTop)
            {
                _settings.PinToDesktop = false;
            }

            _suppressUiEvents = true;
            ChkAlwaysOnTop.IsChecked = _settings.AlwaysOnTop;
            ChkPinToDesktop.IsChecked = _settings.PinToDesktop;
            _suppressUiEvents = false;

            _settings.Save();
            ApplyWindowLayering();
            UpdateQuickPinVisual();
        }

        // --- Mixer Interactions ---

        private void CmbOutputDevice_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            if (CmbOutputDevice.SelectedItem is AudioDeviceInfo dev && !string.IsNullOrEmpty(dev.Id))
            {
                _service.SetDefaultOutputDevice(dev.Id);
            }
        }

        private void CmbOutputDevice_DropDownOpened(object? sender, EventArgs e)
        {
            _service.RefreshDevices();
            SyncSelectedDevice();
        }

        private void BtnMasterMute_Click(object sender, RoutedEventArgs e) => _service.ToggleMasterMute();

        private void SliderMaster_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsVisible || _suppressUiEvents) return;
            int val = (int)Math.Round(e.NewValue);
            if (val != _service.MasterVolume)
            {
                _service.SetMasterVolume(val);
            }
        }

        private void MasterVolume_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            int step = Math.Max(1, _settings.ScrollStepPercent);
            _service.AdjustMasterVolume(e.Delta > 0 ? step : -step);
            e.Handled = true;
        }

        private void BtnSessionMute_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string sessionId)
            {
                _service.ToggleSessionMute(sessionId);
            }
        }

        private void SliderSession_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsVisible || _suppressUiEvents) return;
            if (sender is Slider slider && slider.Tag is string sessionId)
            {
                int val = (int)Math.Round(e.NewValue);
                var session = _service.Sessions.FirstOrDefault(s => s.SessionId == sessionId);
                if (session != null && val != session.VolumePercent)
                {
                    _service.SetSessionVolume(sessionId, val);
                }
            }
        }

        private void AppSession_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is string sessionId)
            {
                var session = _service.Sessions.FirstOrDefault(s => s.SessionId == sessionId);
                if (session != null)
                {
                    int step = Math.Max(1, _settings.ScrollStepPercent);
                    _service.SetSessionVolume(sessionId, session.VolumePercent + (e.Delta > 0 ? step : -step));
                    e.Handled = true;
                }
            }
        }

        // --- Settings Handlers ---

        private void ThemeMode_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;

            if (RadioThemeLight.IsChecked == true) _settings.ThemeMode = "Light";
            else if (RadioThemeDark.IsChecked == true) _settings.ThemeMode = "Dark";
            else _settings.ThemeMode = "System";

            _settings.Save();
            ApplyTheme(_settings.ThemeMode);
        }

        private void BackdropMode_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;

            if (RadioBackdropMica.IsChecked == true) _settings.BackdropMode = "Mica";
            else if (RadioBackdropSolid.IsChecked == true) _settings.BackdropMode = "Solid";
            else _settings.BackdropMode = "Acrylic";

            _settings.Save();
            ApplyTheme(_settings.ThemeMode);
        }

        private void ChkAutoStart_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;
            bool enable = ChkAutoStart.IsChecked == true;
            string exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                _settings.SetAutoStart(enable, exePath);
            }
        }

        private void ChkSetting_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;

            _settings.ShowInTaskbar = ChkShowInTaskbar.IsChecked == true;
            _settings.ShowSystemSounds = ChkShowSystemSounds.IsChecked == true;
            _settings.HideInactiveApps = ChkHideInactiveApps.IsChecked == true;
            _settings.ShowPeakMeters = ChkShowPeakMeters.IsChecked == true;
            _settings.Save();

            ApplyWindowTaskbarStyle();
            _service.Configure(_settings.ShowSystemSounds, _settings.HideInactiveApps, _settings.ShowPeakMeters);
        }

        private void ChkLayering_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;

            if (sender == ChkPinToDesktop && ChkPinToDesktop.IsChecked == true)
            {
                ChkAlwaysOnTop.IsChecked = false;
            }
            else if (sender == ChkAlwaysOnTop && ChkAlwaysOnTop.IsChecked == true)
            {
                ChkPinToDesktop.IsChecked = false;
            }

            _settings.AlwaysOnTop = ChkAlwaysOnTop.IsChecked == true;
            _settings.PinToDesktop = ChkPinToDesktop.IsChecked == true;
            _settings.Save();

            ApplyWindowLayering();
            UpdateQuickPinVisual();
        }

        private void SliderOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_suppressUiEvents || TxtOpacityValue == null) return;
            int pct = (int)Math.Round(e.NewValue);
            _settings.Opacity = pct / 100.0;
            TxtOpacityValue.Text = $"{pct}%";
            _settings.Save();
            ApplyTheme(_settings.ThemeMode);
        }

        private void Window_LocationChanged(object? sender, EventArgs e)
        {
            if (!_isInitialized || !IsVisible) return;
            _settings.WindowLeft = Left;
            _settings.WindowTop = Top;
            _saveLocationTimer.Stop();
            _saveLocationTimer.Start();
        }

        private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_isExplicitExit)
            {
                e.Cancel = true;
                HideToTray();
            }
        }

        public void ExitApplication()
        {
            _isExplicitExit = true;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _service.Sessions.CollectionChanged -= OnSessionsCollectionChanged;
            _trayManager?.Dispose();
            _service.Dispose();
            Application.Current.Shutdown();
        }
    }
}
