using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace Timeboard.Core
{
    /// <summary>
    /// Minimal diagnostic log at %LOCALAPPDATA%\Timeboard\timeboard.log. A screensaver has no console and must never
    /// show an error dialog, so this is where failures go. Logging never throws.
    /// </summary>
    public static class AppLog
    {
        /// <summary>When the file grows past this size, the oldest half is dropped.</summary>
        public const long MaxBytes = 256 * 1024;

        private static readonly object Gate = new object();
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static readonly string DefaultLogPath = ComputeDefaultPath();
        private static volatile string _overridePath; // self tests only

        public static string LogPath => _overridePath ?? DefaultLogPath;

        public static void Info(string message) => Write("INFO", message, null);

        public static void Error(string message, Exception ex = null) => Write("ERROR", message, ex);

        /// <summary>Redirects logging to <paramref name="path"/> until the returned scope is disposed (self tests).</summary>
        internal static IDisposable RedirectForTesting(string path)
        {
            lock (Gate)
            {
                string previous = _overridePath;
                _overridePath = path;
                return new Scope(() =>
                {
                    lock (Gate)
                    {
                        _overridePath = previous;
                    }
                });
            }
        }

        private static void Write(string level, string message, Exception ex)
        {
            try
            {
                var entry = new StringBuilder()
                    .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                    .Append(" [").Append(level).Append("] [pid ").Append(CurrentProcessId).Append("] ")
                    .Append(message ?? "");
                if (ex != null)
                {
                    entry.AppendLine().Append(ex);
                }

                entry.AppendLine();

                lock (Gate)
                {
                    string path = LogPath;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    TrimIfTooLarge(path);
                    File.AppendAllText(path, entry.ToString(), Utf8NoBom);
                }
            }
            catch
            {
                // Logging is best effort: a full disk or locked file must not take the screensaver down.
            }
        }

        /// <summary>Keeps roughly the newest half of the file, starting at a line boundary.</summary>
        private static void TrimIfTooLarge(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= MaxBytes)
            {
                return;
            }

            byte[] bytes = File.ReadAllBytes(path);
            int start = bytes.Length / 2;
            int newline = Array.IndexOf(bytes, (byte)'\n', start);
            start = newline >= 0 ? newline + 1 : bytes.Length;

            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                stream.Write(bytes, start, bytes.Length - start);
            }
        }

        private static int CurrentProcessId
        {
            get
            {
                using (var process = Process.GetCurrentProcess())
                {
                    return process.Id;
                }
            }
        }

        private static string ComputeDefaultPath()
        {
            const string fileName = "timeboard.log";
            try
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(root))
                {
                    root = Path.GetTempPath();
                }

                return Path.Combine(root, "Timeboard", fileName);
            }
            catch
            {
                // Broken profile environment: a type initializer must not throw, so fall back to a bare
                // file name (writes will then fail quietly instead of crashing).
                return fileName;
            }
        }

        private sealed class Scope : IDisposable
        {
            private Action _onDispose;

            public Scope(Action onDispose) => _onDispose = onDispose;

            public void Dispose()
            {
                _onDispose?.Invoke();
                _onDispose = null;
            }
        }
    }
}
