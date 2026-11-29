using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Timeboard.Core
{
    /// <summary>Loads and saves <see cref="TimeboardSettings"/> as indented UTF-8 JSON.</summary>
    public static class SettingsStore
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        /// <summary>%APPDATA%\Timeboard\settings.json</summary>
        public static string DefaultPath { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Timeboard", "settings.json");

        /// <summary>
        /// Reads settings from <paramref name="path"/> (default: <see cref="DefaultPath"/>). Never throws: a missing
        /// file yields the defaults, an unreadable or corrupt one is logged, copied to
        /// <see cref="BackupPath"/> (so a later Save cannot destroy the user's zones) and also yields the defaults.
        /// The result is always normalized.
        /// </summary>
        public static TimeboardSettings Load(string path = null)
        {
            path = Resolve(path);
            TimeboardSettings settings;
            try
            {
                settings = File.Exists(path)
                    ? Deserialize(File.ReadAllText(path, Encoding.UTF8))
                    : TimeboardSettings.CreateDefault();
            }
            catch (Exception ex)
            {
                AppLog.Error($"Could not read settings from \"{path}\"; using defaults.", ex);
                TryBackupUnreadable(path);
                settings = TimeboardSettings.CreateDefault();
            }

            settings.Normalize();
            return settings;
        }

        /// <summary>Where <see cref="Load"/> keeps a copy of an unreadable settings file: "settings.json.bad".</summary>
        internal static string BackupPath(string path = null) => Resolve(path) + ".bad";

        /// <summary>
        /// Writes <paramref name="settings"/> to <paramref name="path"/> (default: <see cref="DefaultPath"/>),
        /// creating the directory if needed. The file is replaced atomically, so a crash never leaves a
        /// half-written file behind. Any failure is reported as an <see cref="IOException"/>.
        /// </summary>
        public static void Save(TimeboardSettings settings, string path = null)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            path = Resolve(path);
            string tempPath = null;
            try
            {
                string fullPath = Path.GetFullPath(path);
                string directory = Path.GetDirectoryName(fullPath);
                Directory.CreateDirectory(directory);

                // Write next to the target so the final replace is a same-volume rename.
                tempPath = Path.Combine(directory, $"{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
                byte[] bytes = Utf8NoBom.GetBytes(Serialize(settings));
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(fullPath))
                {
                    File.Replace(tempPath, fullPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tempPath, fullPath);
                }

                tempPath = null;
            }
            catch (Exception ex) when (!(ex is IOException))
            {
                // UnauthorizedAccessException, NotSupportedException (bad path) etc.: present one failure type.
                throw new IOException($"Could not save settings to \"{path}\": {ex.Message}", ex);
            }
            finally
            {
                if (tempPath != null)
                {
                    TryDelete(tempPath);
                }
            }
        }

        /// <summary>Indented JSON for <paramref name="settings"/>.</summary>
        public static string Serialize(TimeboardSettings settings)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            using (var stream = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, ownsStream: false, indent: true))
                {
                    CreateSerializer().WriteObject(writer, settings);
                    writer.Flush();
                }

                return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length).TrimStart('\uFEFF');
            }
        }

        /// <summary>Parses settings JSON. Throws on invalid JSON; the caller is responsible for normalizing.</summary>
        public static TimeboardSettings Deserialize(string json)
        {
            if (json == null)
            {
                throw new ArgumentNullException(nameof(json));
            }

            // The serializer quietly accepts other roots (e.g. an array) as an empty object; settings must be an object.
            json = json.TrimStart(' ', '\t', '\r', '\n', '\uFEFF');
            if (!json.StartsWith("{", StringComparison.Ordinal))
            {
                throw new SerializationException("The settings JSON is not an object.");
            }

            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                return (TimeboardSettings)CreateSerializer().ReadObject(stream);
            }
        }

        private static DataContractJsonSerializer CreateSerializer() =>
            new DataContractJsonSerializer(typeof(TimeboardSettings));

        private static string Resolve(string path) => string.IsNullOrWhiteSpace(path) ? DefaultPath : path;

        /// <summary>
        /// Copies (never moves) an unreadable settings file to <see cref="BackupPath"/>: Load runs on every
        /// screensaver start and for dev renders, so the source must stay untouched. An existing backup is never
        /// overwritten, as it may hold the user's last hand edit before the dialog saved defaults over it.
        /// </summary>
        private static void TryBackupUnreadable(string path)
        {
            try
            {
                string backup = BackupPath(path);
                if (File.Exists(path) && !File.Exists(backup))
                {
                    File.Copy(path, backup);
                    AppLog.Info($"Kept a copy of the unreadable settings as \"{backup}\".");
                }
            }
            catch (Exception ex)
            {
                AppLog.Error($"Could not back up unreadable settings \"{path}\".", ex);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                AppLog.Error($"Could not delete temporary file \"{path}\".", ex);
            }
        }
    }
}
