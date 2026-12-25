using System;
using System.IO;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// Locates the Pbx.Oracle testbed — the minimal benchmark solution
    /// (Oracle.Core library + Oracle.Cli executable + Oracle.Tests xunit
    /// project) used as ground-truth material for the Pbx test suite.
    ///
    /// All tests receive a pristine sandbox copy of the oracle tree so that
    /// generated output never touches the checked-in sources.
    /// </summary>
    public static class OracleTestbed
    {
        /// <summary>
        /// Finds the oracle solution directory (the one containing Oracle.sln).
        /// Resolution order:
        ///   1. PBX_ORACLE_ROOT environment variable (must point at the dir with Oracle.sln).
        ///   2. Walk up from the test assembly base directory looking for
        ///      Pbx.Oracle/oracle/Oracle.sln (in-tree layout), falling back to
        ///      pbx-oracle/oracle/Oracle.sln (legacy sibling checkout).
        /// </summary>
        public static string FindOracleSourceRoot()
        {
            var fromEnv = Environment.GetEnvironmentVariable("PBX_ORACLE_ROOT");
            if (!string.IsNullOrEmpty(fromEnv))
            {
                var envRoot = Path.GetFullPath(fromEnv);
                if (File.Exists(Path.Combine(envRoot, "Oracle.sln")))
                {
                    return envRoot;
                }
                throw new DirectoryNotFoundException(
                    $"PBX_ORACLE_ROOT does not point at an oracle solution directory (no Oracle.sln found): {envRoot}");
            }

            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                // In-tree layout: the oracle ships inside the Pbx repo as Pbx.Oracle/.
                var embedded = Path.Combine(dir.FullName, "Pbx.Oracle", "oracle");
                if (File.Exists(Path.Combine(embedded, "Oracle.sln")))
                {
                    return embedded;
                }
                // Legacy sibling layout: Pbx-Oracle checked out alongside the Pbx repo.
                var sibling = Path.Combine(dir.FullName, "pbx-oracle", "oracle");
                if (File.Exists(Path.Combine(sibling, "Oracle.sln")))
                {
                    return sibling;
                }
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException(
                "Pbx.Oracle testbed not found. Set PBX_ORACLE_ROOT to the directory containing Oracle.sln.");
        }

        /// <summary>
        /// Copies the oracle tree (excluding bin/obj build output) into a fresh
        /// temporary directory. The caller owns the result and must delete it.
        /// </summary>
        public static string CreateSandbox()
        {
            var src = FindOracleSourceRoot();
            var dst = Path.Combine(Path.GetTempPath(), "pbx-oracle-sandbox-" + Guid.NewGuid().ToString("N"));
            CopyTree(src, dst);
            return dst;
        }

        /// <summary>
        /// Recursively copies a directory tree, skipping any directory named
        /// bin or obj (build output that must never be part of a fixture).
        /// </summary>
        public static void CopyTree(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var dir in Directory.GetDirectories(src))
            {
                var name = Path.GetFileName(dir);
                if (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                CopyTree(dir, Path.Combine(dst, name));
            }
            foreach (var file in Directory.GetFiles(src))
            {
                File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), overwrite: true);
            }
        }

        /// <summary>
        /// Absolute path of a project's handwritten csproj inside a sandbox.
        /// </summary>
        public static string ProjectCsproj(string sandboxRoot, string projectName) =>
            Path.Combine(sandboxRoot, projectName, projectName + ".csproj");

        /// <summary>
        /// Runs <paramref name="action"/> with Console.Out redirected, returning
        /// everything the code under test wrote (warnings, errors, diagnostics).
        /// </summary>
        public static string CaptureConsole(Action action)
        {
            var captured = new StringWriter();
            var originalOut = Console.Out;
            Console.SetOut(captured);
            try
            {
                action();
            }
            finally
            {
                Console.SetOut(originalOut);
            }
            return captured.ToString();
        }
    }
}