using System;
using System.Diagnostics;
using System.Windows.Forms;
using SoundMixerWidget.Helpers;
using SoundMixerWidget.Models;
using Application = System.Windows.Application;

namespace SoundMixerWidget.Services
{
    public class TrayManager : IDisposable
    {
        private readonly AudioMixerService _service;
        private readonly AppSettings _settings;
        private readonly Action _onToggleWindow;
        private readonly Action _onOpenSettings;
        private readonly Action _onExit;

        private NotifyIcon? _trayIcon;
        private bool _disposed;

        public TrayManager(
            AudioMixerService service,
            AppSettings settings,
            Action onToggleWindow,
            Action onOpenSettings,
            Action onExit)
        {
            _service = service;
            _settings = settings;
            _onToggleWindow = onToggleWindow;
            _onOpenSettings = onOpenSettings;
            _onExit = onExit;

            SetupTrayIcon();
            _service.MasterAudioChanged += () =>
            {
                if (!_disposed)
                {
                    Application.Current?.Dispatcher.BeginInvoke(UpdateTrayIcon);
                }
            };
            UpdateTrayIcon();
        }

        private bool IsEffectiveDarkTaskbar()
        {
            return _settings.ThemeMode switch
            {
                "Dark" => true,
                "Light" => false,
                _ => ThemeHelper.IsTaskbarDarkTheme()
            };
        }

        private void SetupTrayIcon()
        {
            try
            {
                int size = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSMICON);
                if (size <= 0) size = 16;

                _trayIcon = new NotifyIcon
                {
                    Icon = TrayIconGenerator.CreateVolumeIcon(_service.MasterVolume, _service.IsMasterMuted, IsEffectiveDarkTaskbar(), size),
                    Visible = true,
                    Text = "SoundMixer Widget"
                };

                _trayIcon.MouseClick += (_, e) =>
                {
                    if (e.Button == MouseButtons.Left)
                    {
                        _onToggleWindow();
                    }
                    else if (e.Button == MouseButtons.Middle)
                    {
                        _service.ToggleMasterMute();
                    }
                };

                _trayIcon.ContextMenuStrip = CreateContextMenu();
            }
            catch (Exception ex)
            {
                AppLogger.Log($"SetupTrayIcon error: {ex.Message}");
            }
        }

        public void UpdateTrayIcon()
        {
            if (_disposed || _trayIcon == null) return;

            try
            {
                int size = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSMICON);
                if (size <= 0) size = 16;

                var newIcon = TrayIconGenerator.CreateVolumeIcon(
                    _service.MasterVolume,
                    _service.IsMasterMuted,
                    IsEffectiveDarkTaskbar(),
                    size);

                var oldIcon = _trayIcon.Icon;
                _trayIcon.Icon = newIcon;
                oldIcon?.Dispose();

                string tooltip = _service.IsMasterMuted
                    ? $"SoundMixer: Mudo ({_service.DefaultDeviceName})"
                    : $"SoundMixer: {_service.MasterVolume}% ({_service.DefaultDeviceName})";
                _trayIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
            }
            catch { }
        }

        private ContextMenuStrip CreateContextMenu()
        {
            var menu = new ContextMenuStrip();

            var itemToggle = new ToolStripMenuItem("Mostrar / Ocultar Widget");
            itemToggle.Click += (_, _) => _onToggleWindow();
            menu.Items.Add(itemToggle);

            var itemMute = new ToolStripMenuItem("Silenciar / Ativar Som Principal");
            itemMute.Click += (_, _) => _service.ToggleMasterMute();
            menu.Items.Add(itemMute);

            var itemSettings = new ToolStripMenuItem("Configurações");
            itemSettings.Click += (_, _) => _onOpenSettings();
            menu.Items.Add(itemSettings);

            var itemWinSound = new ToolStripMenuItem("Configurações de Som do Windows");
            itemWinSound.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo("ms-settings:apps-volume") { UseShellExecute = true }); } catch { }
            };
            menu.Items.Add(itemWinSound);

            menu.Items.Add(new ToolStripSeparator());

            var itemExit = new ToolStripMenuItem("Fechar Widget");
            itemExit.Click += (_, _) => _onExit();
            menu.Items.Add(itemExit);

            return menu;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_trayIcon != null)
            {
                try
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Icon?.Dispose();
                    _trayIcon.Dispose();
                }
                catch { }
                _trayIcon = null;
            }
        }
    }
}
