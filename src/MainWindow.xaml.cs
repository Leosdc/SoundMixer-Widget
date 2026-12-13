using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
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
            new WindowInteropHelper(this).EnsureHandle();
            InitializeWidget();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var source = (HwndSource?)PresentationSource.FromVisual(this);
            source?.AddHook(WndProc);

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
                CmbOutputDevice.ItemsSource = _service.Devices;
                _service.DevicesChanged += SyncSelectedDevice;
                _service.Configure(_settings.ShowSystemSounds, _settings.HideInactiveApps, _settings.ShowPeakMeters);

                // Apply Windows 11 Theme
                ApplyTheme(_settings.ThemeMode);

                // Populate Settings UI
                if (_settings.ThemeMode == "Light") RadioThemeLight.IsChecked = true;
                else if (_settings.ThemeMode == "Dark") RadioThemeDark.IsChecked = true;
                else RadioThemeSystem.IsChecked = true;

                ChkAutoStart.IsChecked = _settings.AutoStart;
                ChkShowInTaskbar.IsChecked = _settings.ShowInTaskbar;
                ChkShowSystemSounds.IsChecked = _settings.ShowSystemSounds;
                ChkHideInactiveApps.IsChecked = _settings.HideInactiveApps;
                ChkShowPeakMeters.IsChecked = _settings.ShowPeakMeters;
                ChkAlwaysOnTop.IsChecked = _settings.AlwaysOnTop;
                ChkPinToDesktop.IsChecked = _settings.PinToDesktop;

                int opPct = (int)Math.Round(Math.Clamp(_settings.Opacity, 0.5, 1.0) * 100);
                SliderOpacity.Value = opPct;
                MainFrame.Opacity = _settings.Opacity;
                TxtOpacityValue.Text = $"{opPct}%";

                ShowInTaskbar = _settings.ShowInTaskbar;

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
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void SetDefaultPosition()
        {
            Left = SystemParameters.WorkArea.Right - Width - 24;
            Top = Math.Max(40, SystemParameters.WorkArea.Top + 60);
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

            ThemeHelper.ApplyFluentTheme(Application.Current.Resources, isDark);
            _trayManager?.UpdateTrayIcon();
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
            ApplyWindowLayering();
            _service.SetUiExpanded(true);
            SyncSelectedDevice();
        }

        private void SetSettingsView(bool showSettings)
        {
            _isSettingsOpen = showSettings;
            MixerViewPanel.Visibility = showSettings ? Visibility.Collapsed : Visibility.Visible;
            SettingsViewPanel.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;
            TxtHeaderTitle.Text = showSettings ? "Configurações" : "Mixer de Volume";
            TxtHeaderSubtitle.Text = showSettings ? "Preferências do SoundMixer Widget" : "Windows 11 Audio Control";
            TxtSettingsBtnGlyph.Text = showSettings ? "\uE72B" : "\uE713";
            BtnToggleSettings.ToolTip = showSettings ? "Voltar ao Mixer" : "Configurações";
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
            try { Process.Start(new ProcessStartInfo("ms-settings:apps-volume") { UseShellExecute = true }); } catch { }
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
        }

        private void SliderOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_suppressUiEvents || MainFrame == null || TxtOpacityValue == null) return;
            int pct = (int)Math.Round(e.NewValue);
            _settings.Opacity = pct / 100.0;
            MainFrame.Opacity = _settings.Opacity;
            TxtOpacityValue.Text = $"{pct}%";
            _settings.Save();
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
            _trayManager?.Dispose();
            _service.Dispose();
            Application.Current.Shutdown();
        }
    }
}
