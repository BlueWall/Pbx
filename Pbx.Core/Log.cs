using System;

namespace Pbx.Core
{
    /// <summary>
    /// Console output verbosity levels.
    /// Quiet hides informational and warning output (errors only);
    /// Normal (default) preserves the historical output;
    /// Verbose adds debug-level detail.
    /// </summary>
    public enum LogVerbosity
    {
        Quiet = 0,
        Normal = 1,
        Verbose = 2
    }

    /// <summary>
    /// Central console gateway for engine output. Every Console write in
    /// Pbx.Core and Pbx.Cli flows through here so that --quiet / --verbose
    /// are honored uniformly:
    ///   - Error:  always emitted (stderr), regardless of level.
    ///   - Warn:   emitted at Normal and above.
    ///   - Info:   emitted at Normal and above (progress/banner).
    ///   - Debug:  emitted at Verbose only.
    ///   - Always: bypasses levels (usage text, explicit data queries).
    /// Warnings and information share Console.Out to preserve the historical
    /// single-stream output contract; errors go to stderr so CI can separate them.
    /// </summary>
    public static class Log
    {
        public static LogVerbosity Verbosity { get; set; } = LogVerbosity.Normal;

        public static void Info(string message)
        {
            if (Verbosity >= LogVerbosity.Normal)
                Console.WriteLine(message);
        }

        public static void Warn(string message)
        {
            if (Verbosity >= LogVerbosity.Normal)
                Console.WriteLine(message);
        }

        public static void Debug(string message)
        {
            if (Verbosity >= LogVerbosity.Verbose)
                Console.WriteLine(message);
        }

        public static void Error(string message)
        {
            Console.Error.WriteLine(message);
        }

        /// <summary>Unconditional stdout write: usage text and data queries (e.g. /schema dump).</summary>
        public static void Always(string message)
        {
            Console.WriteLine(message);
        }
    }
}