using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Timeboard.Core
{
    /// <summary>What the process was launched to do.</summary>
    public enum LaunchMode
    {
        Configure,
        ScreenSaver,
        Preview,
        ChangePassword,
        Windowed,
        Render,
        RenderConfig,
        RenderAddZone,
        SelfTest,
    }

    /// <summary>The parsed command line.</summary>
    public sealed class LaunchOptions
    {
        public LaunchOptions(LaunchMode mode, IntPtr windowHandle, string outputPath, string settingsPath,
                             IDictionary<string, string> named)
        {
            Mode = mode;
            WindowHandle = windowHandle;
            OutputPath = outputPath;
            SettingsPath = settingsPath;
            Named = new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(named ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase));
        }

        public LaunchMode Mode { get; }

        /// <summary>The /p, /c or /a window handle, or <see cref="IntPtr.Zero"/>.</summary>
        public IntPtr WindowHandle { get; }

        /// <summary>The output file of /render* (first plain argument) or /selftest (--out).</summary>
        public string OutputPath { get; }

        /// <summary>--settings path, or null for the default settings file.</summary>
        public string SettingsPath { get; }

        /// <summary>Every --key value pair (keys without "--", case-insensitive); bare flags map to "true".</summary>
        public IReadOnlyDictionary<string, string> Named { get; }

        public string Get(string key, string fallback = null) =>
            Named.TryGetValue(CommandLine.KeyOf(key), out string value) ? value : fallback;

        /// <summary>The value parsed with the invariant culture, or <paramref name="fallback"/> if missing or not a finite number.</summary>
        public double GetDouble(string key, double fallback) =>
            double.TryParse(Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) &&
            !double.IsNaN(value) && !double.IsInfinity(value)
                ? value
                : fallback;

        public bool Has(string key) => Named.ContainsKey(CommandLine.KeyOf(key));
    }

    /// <summary>
    /// Parses the Windows screensaver arguments (/s, /p hwnd, /c[:hwnd], /a hwnd, none) and the developer
    /// switches (/w, /render*, /selftest) plus "--key value" options, which may appear anywhere.
    /// </summary>
    public static class CommandLine
    {
        public const string FlagValue = "true";

        // Options that never take a value, so "/render --preview out.png" keeps out.png as the output path.
        private static readonly HashSet<string> BareFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "preview" };

        /// <summary>Never throws; anything unrecognized means Configure, as Windows expects.</summary>
        public static LaunchOptions Parse(string[] args)
        {
            args ??= Array.Empty<string>();
            var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // keys given without a value
            LaunchMode? mode = null;
            IntPtr handle = IntPtr.Zero;
            string positional = null;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i]?.Trim();
                if (string.IsNullOrEmpty(arg))
                {
                    continue;
                }

                if (IsOption(arg))
                {
                    i = ReadOption(args, i, named, flags);
                }
                else if (mode == null)
                {
                    // The first argument that isn't a --option decides the mode; anything unrecognized means Configure.
                    LaunchMode? recognized = ReadSwitch(arg, out string inlineValue);
                    mode = recognized ?? LaunchMode.Configure;
                    if (recognized == LaunchMode.Preview || recognized == LaunchMode.Configure || recognized == LaunchMode.ChangePassword)
                    {
                        if (inlineValue != null)
                        {
                            TryParseHandle(inlineValue, out handle);
                        }
                        else if (i + 1 < args.Length && TryParseHandle(args[i + 1], out handle))
                        {
                            i++;
                        }
                    }
                }
                else
                {
                    positional ??= arg;
                }
            }

            LaunchMode resolved = mode ?? LaunchMode.Configure;
            string ValueOf(string key) => named.TryGetValue(key, out string v) && !flags.Contains(key) ? v : null;

            string outputPath = resolved == LaunchMode.Render || resolved == LaunchMode.RenderConfig || resolved == LaunchMode.RenderAddZone
                ? positional ?? ValueOf("out")
                : resolved == LaunchMode.SelfTest ? ValueOf("out") : null;

            return new LaunchOptions(resolved, handle, outputPath, ValueOf("settings"), named);
        }

        /// <summary>"--width" or "width" -> "width".</summary>
        internal static string KeyOf(string key) => (key ?? "").Trim().TrimStart('-');

        private static bool IsOption(string arg) => arg.Length > 2 && arg.StartsWith("--", StringComparison.Ordinal);

        /// <summary>Reads "--key value", "--key=value" or a bare "--flag"; returns the index of the last argument consumed.</summary>
        private static int ReadOption(string[] args, int i, Dictionary<string, string> named, HashSet<string> flags)
        {
            string body = args[i].Trim().Substring(2);
            int equals = body.IndexOf('=');
            if (equals > 0)
            {
                Store(body.Substring(0, equals), body.Substring(equals + 1), named, flags, isFlag: false);
                return i;
            }

            string next = i + 1 < args.Length ? args[i + 1] : null;
            if (!BareFlags.Contains(body) && next != null && !IsOption(next.Trim()))
            {
                Store(body, next, named, flags, isFlag: false);
                return i + 1;
            }

            Store(body, FlagValue, named, flags, isFlag: true);
            return i;
        }

        private static void Store(string key, string value, Dictionary<string, string> named, HashSet<string> flags, bool isFlag)
        {
            key = key.Trim();
            if (key.Length == 0)
            {
                return;
            }

            named[key] = value;
            if (isFlag)
            {
                flags.Add(key);
            }
            else
            {
                flags.Remove(key);
            }
        }

        /// <summary>
        /// Maps "/s", "-S", "/c:123" etc. to a mode, or null if <paramref name="arg"/> is not a known switch;
        /// <paramref name="inlineValue"/> receives the text after ':'.
        /// </summary>
        private static LaunchMode? ReadSwitch(string arg, out string inlineValue)
        {
            inlineValue = null;
            if (arg.Length < 2 || (arg[0] != '/' && arg[0] != '-'))
            {
                return null;
            }

            string name = arg.Substring(1);
            int colon = name.IndexOf(':');
            if (colon >= 0)
            {
                inlineValue = name.Substring(colon + 1);
                name = name.Substring(0, colon);
            }

            switch (name.ToLowerInvariant())
            {
                case "s": return LaunchMode.ScreenSaver;
                case "p": return LaunchMode.Preview;
                case "c": return LaunchMode.Configure;
                case "a": return LaunchMode.ChangePassword;
                case "w": return LaunchMode.Windowed;
                case "render": return LaunchMode.Render;
                case "render-config": return LaunchMode.RenderConfig;
                case "render-addzone": return LaunchMode.RenderAddZone;
                case "selftest": return LaunchMode.SelfTest;
                default: return null;
            }
        }

        /// <summary>Signed 64-bit decimal or 0x-prefixed hex. Values beyond the pointer size keep their low bits.</summary>
        private static bool TryParseHandle(string text, out IntPtr handle)
        {
            handle = IntPtr.Zero;
            text = text?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            long value;
            bool parsed = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? long.TryParse(text.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)
                : long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

            if (!parsed && ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong unsigned))
            {
                value = unchecked((long)unsigned);
                parsed = true;
            }

            if (!parsed)
            {
                return false;
            }

            // HWNDs are 32-bit values; on a 32-bit process keep the low 32 bits rather than overflow.
            handle = IntPtr.Size == 8 ? new IntPtr(value) : new IntPtr(unchecked((int)value));
            return true;
        }
    }
}
