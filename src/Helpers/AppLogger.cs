using System;
using System.IO;

namespace SoundMixerWidget.Helpers
{
    public static class AppLogger
    {
        private static readonly object LockObj = new();

        private static string LogFilePath
        {
            get
            {
                var folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SoundMixerWidget");
                Directory.CreateDirectory(folder);
                return Path.Combine(folder, "app.log");
            }
        }

        public static void Log(string message)
        {
            try
            {
                lock (LockObj)
                {
                    var path = LogFilePath;
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > 512 * 1024)
                    {
                        File.WriteAllText(path, string.Empty);
                    }
                    File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}");
                }
            }
            catch { }
        }
    }
}
