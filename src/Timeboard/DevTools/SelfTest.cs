using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Timeboard.DevTools
{
    /// <summary>
    /// "/selftest": runs the Core, Board, Config and Host checks, printing "PASS name" / "FAIL name: message" lines
    /// and a summary. Tests never show UI and never touch the user's real settings file.
    /// </summary>
    public static partial class SelfTest
    {
        /// <summary>Runs every test; returns 0 if all passed, otherwise 1.</summary>
        public static int Run(TextWriter output)
        {
            var ctx = new SelfTestContext(output ?? Console.Out);
            ctx.Run("Core tests", () => RunCoreTests(ctx));
            ctx.Run("Board tests", () => RunBoardTests(ctx));
            ctx.Run("Config tests", () => Timeboard.Config.ConfigSelfTests.Run(ctx));
            ctx.Run("Host tests", () => RunHostTests(ctx));
            return ctx.Finish();
        }
    }

    /// <summary>Records check results and writes one line per check.</summary>
    public sealed class SelfTestContext
    {
        private readonly TextWriter _output;

        public SelfTestContext(TextWriter output)
        {
            _output = output ?? throw new ArgumentNullException(nameof(output));
        }

        public int Passed { get; private set; }

        public int Failed { get; private set; }

        public void Check(string name, bool condition, string message = null)
        {
            if (condition)
            {
                Passed++;
                _output.WriteLine($"PASS {name}");
            }
            else
            {
                Failed++;
                _output.WriteLine(string.IsNullOrEmpty(message) ? $"FAIL {name}" : $"FAIL {name}: {message}");
            }
        }

        /// <summary>Equality check; sequences (other than strings) are compared element by element.</summary>
        public void Equal<T>(string name, T expected, T actual)
        {
            bool equal = expected is IEnumerable e && actual is IEnumerable a && !(expected is string)
                ? e.Cast<object>().SequenceEqual(a.Cast<object>())
                : EqualityComparer<T>.Default.Equals(expected, actual);
            Check(name, equal, equal ? null : $"expected {Describe(expected)}, got {Describe(actual)}");
        }

        /// <summary>
        /// Runs a test body. An exception is reported as a failure of <paramref name="name"/>; a body that completes
        /// without recording any check of its own counts as one pass.
        /// </summary>
        public void Run(string name, Action test)
        {
            int before = Passed + Failed;
            try
            {
                test();
                if (Passed + Failed == before)
                {
                    Check(name, true);
                }
            }
            catch (Exception ex)
            {
                Check(name, false, $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Prints the summary and returns the process exit code.</summary>
        internal int Finish()
        {
            _output.WriteLine($"{Passed} passed, {Failed} failed");
            _output.Flush();
            return Failed == 0 ? 0 : 1;
        }

        private static string Describe(object value)
        {
            switch (value)
            {
                case null:
                    return "null";
                case string s:
                    return "\"" + s + "\"";
                case IEnumerable items:
                    return "[" + string.Join(", ", items.Cast<object>().Select(Describe)) + "]";
                case IFormattable formattable:
                    return formattable.ToString(null, CultureInfo.InvariantCulture);
                default:
                    return value.ToString();
            }
        }
    }
}
