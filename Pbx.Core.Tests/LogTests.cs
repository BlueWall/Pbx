using System;
using System.IO;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// Log gateway behavior: Quiet hides info/warn (errors still reach stderr),
    /// Normal (default) preserves the historical single-stream output, Verbose
    /// adds debug detail. Console state is process-global, so this class joins
    /// the ConsoleIO collection to serialize with every console-capturing test.
    /// </summary>
    [Collection("ConsoleIO")]
    public class LogTests : IDisposable
    {
        private readonly LogVerbosity _originalVerbosity = Log.Verbosity;
        private readonly TextWriter _originalOut = Console.Out;
        private readonly TextWriter _originalError = Console.Error;
        private readonly StringWriter _out = new();
        private readonly StringWriter _error = new();

        public LogTests()
        {
            Console.SetOut(_out);
            Console.SetError(_error);
        }

        public void Dispose()
        {
            Log.Verbosity = _originalVerbosity;
            Console.SetOut(_originalOut);
            Console.SetError(_originalError);
        }

        [Fact]
        public void TestQuietHidesInfoAndWarnButShowsErrors()
        {
            Log.Verbosity = LogVerbosity.Quiet;
            Log.Info("info-text");
            Log.Warn("warn-text");
            Log.Error("error-text");

            Assert.DoesNotContain("info-text", _out.ToString());
            Assert.DoesNotContain("warn-text", _out.ToString());
            Assert.Contains("error-text", _error.ToString());
        }

        [Fact]
        public void TestNormalShowsInfoAndWarnOnStdout()
        {
            Log.Verbosity = LogVerbosity.Normal;
            Log.Info("info-text");
            Log.Warn("warn-text");
            Log.Debug("debug-text");

            Assert.Contains("info-text", _out.ToString());
            Assert.Contains("warn-text", _out.ToString());
            Assert.DoesNotContain("debug-text", _out.ToString());
        }

        [Fact]
        public void TestVerboseAddsDebugDetail()
        {
            Log.Verbosity = LogVerbosity.Verbose;
            Log.Debug("debug-text");

            Assert.Contains("debug-text", _out.ToString());
        }

        [Fact]
        public void TestAlwaysBypassesQuiet()
        {
            Log.Verbosity = LogVerbosity.Quiet;
            Log.Always("always-text");

            Assert.Contains("always-text", _out.ToString());
        }
    }
}