using System;
using System.IO;
using System.Threading;
using System.Windows;
using SoundMixerWidget.Helpers;

namespace SoundMixerWidget;

public partial class App : System.Windows.Application
{
    private static Mutex? _singleInstanceMutex;

    public App()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstanceMutex = new Mutex(true, @"Local\SoundMixerWidget_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            Shutdown(0);
            return;
        }

        AppLogger.Log("SoundMixerWidget starting...");

        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            try
            {
                var err = $"UnhandledException:\n{args.ExceptionObject}";
                AppLogger.Log(err);
                var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoundMixerWidget");
                Directory.CreateDirectory(logDir);
                File.WriteAllText(Path.Combine(logDir, "crash.log"), err);
            }
            catch { }
        };

        DispatcherUnhandledException += (s, args) =>
        {
            try
            {
                var err = $"DispatcherUnhandledException:\n{args.Exception}";
                AppLogger.Log(err);
                var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoundMixerWidget");
                Directory.CreateDirectory(logDir);
                File.WriteAllText(Path.Combine(logDir, "crash.log"), err);
            }
            catch { }
            args.Handled = true;
        };

        base.OnStartup(e);
        AppLogger.Log("SoundMixerWidget startup completed.");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppLogger.Log($"SoundMixerWidget OnExit with code {e.ApplicationExitCode}.");
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
        catch { }
        base.OnExit(e);
    }
}
