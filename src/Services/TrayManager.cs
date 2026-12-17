using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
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
        private ContextMenuStrip? _contextMenu;
        private Win11MenuRenderer? _menuRenderer;
        private bool _isDarkTheme = true;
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

            _isDarkTheme = IsEffectiveDarkTaskbar();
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

        public void UpdateTheme(bool isDark)
        {
            _isDarkTheme = isDark;
            if (_contextMenu != null && _menuRenderer != null)
            {
                _menuRenderer.IsDark = isDark;
                _contextMenu.BackColor = isDark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249);
                _contextMenu.ForeColor = isDark ? Color.White : Color.FromArgb(26, 26, 26);
                foreach (ToolStripItem item in _contextMenu.Items)
                {
                    item.ForeColor = _contextMenu.ForeColor;
                }
            }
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
                    Text = "Mixer de volume"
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

                _contextMenu = CreateContextMenu();
                _trayIcon.ContextMenuStrip = _contextMenu;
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
                    ? $"Mixer de volume: Mudo ({_service.DefaultDeviceName})"
                    : $"Mixer de volume: {_service.MasterVolume}% ({_service.DefaultDeviceName})";
                _trayIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
            }
            catch (Exception ex)
            {
                AppLogger.Log($"UpdateTrayIcon error: {ex.Message}");
            }
        }

        private ContextMenuStrip CreateContextMenu()
        {
            _menuRenderer = new Win11MenuRenderer(_isDarkTheme);
            var menu = new ContextMenuStrip
            {
                Renderer = _menuRenderer,
                ShowImageMargin = false,
                Padding = new Padding(4, 4, 4, 4),
                Font = new Font("Segoe UI Variable Text", 9.5f, FontStyle.Regular),
                BackColor = _isDarkTheme ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249),
                ForeColor = _isDarkTheme ? Color.White : Color.FromArgb(26, 26, 26)
            };

            menu.HandleCreated += (s, _) =>
            {
                if (s is ContextMenuStrip cms && cms.Handle != IntPtr.Zero)
                {
                    int corner = NativeMethods.DWMWCP_ROUND;
                    NativeMethods.DwmSetWindowAttribute(cms.Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
                    int dark = _isDarkTheme ? 1 : 0;
                    NativeMethods.DwmSetWindowAttribute(cms.Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                }
            };

            menu.Opening += (s, _) =>
            {
                if (s is ContextMenuStrip cms && cms.Handle != IntPtr.Zero)
                {
                    int dark = _isDarkTheme ? 1 : 0;
                    NativeMethods.DwmSetWindowAttribute(cms.Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                }
            };

            AddMenuItem(menu, "Mostrar / Ocultar mixer", () => _onToggleWindow());
            AddMenuItem(menu, "Silenciar / Ativar som", () => _service.ToggleMasterMute());
            AddMenuItem(menu, "Configurações", () => _onOpenSettings());
            AddMenuItem(menu, "Mais configurações de volume", () =>
            {
                try { Process.Start(new ProcessStartInfo("ms-settings:apps-volume") { UseShellExecute = true }); }
                catch (Exception ex) { AppLogger.Log($"Open sound settings error: {ex.Message}"); }
            });

            menu.Items.Add(new ToolStripSeparator());
            AddMenuItem(menu, "Fechar", () => _onExit());

            return menu;
        }

        private static void AddMenuItem(ContextMenuStrip menu, string text, Action onClick)
        {
            var item = new ToolStripMenuItem(text)
            {
                Padding = new Padding(6, 5, 14, 5),
                ForeColor = menu.ForeColor
            };
            item.Click += (_, _) => onClick();
            menu.Items.Add(item);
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
            _contextMenu?.Dispose();
            _contextMenu = null;
        }

        private sealed class Win11MenuRenderer : ToolStripProfessionalRenderer
        {
            public bool IsDark { get; set; }

            public Win11MenuRenderer(bool isDark)
            {
                IsDark = isDark;
                RoundedEdges = true;
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                var bg = IsDark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249);
                using var brush = new SolidBrush(bg);
                e.Graphics.FillRectangle(brush, e.AffectedBounds);
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                var border = IsDark ? Color.FromArgb(64, 64, 64) : Color.FromArgb(218, 218, 218);
                using var pen = new Pen(border, 1f);
                var r = e.AffectedBounds;
                e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected) return;

                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var hover = IsDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0);
                var rect = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
                using var path = CreateRoundedRect(rect, 4);
                using var brush = new SolidBrush(hover);
                e.Graphics.FillPath(brush, path);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                var line = IsDark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0);
                int y = e.Item.Height / 2;
                using var pen = new Pen(line, 1f);
                e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
            }

            private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
            {
                int d = radius * 2;
                var path = new GraphicsPath();
                path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
                path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
                path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
                path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }
        }
    }
}
