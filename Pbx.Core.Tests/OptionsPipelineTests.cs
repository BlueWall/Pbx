using System;
using System.IO;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// TASK-007 / audit F7: the Options pipeline from prebuild.xml through the
    /// parser model into generated SDK-style project output. Every Options element
    /// is either honored in the generated csproj or explicitly warned as unmodeled.
    /// </summary>
    [Collection("ConsoleIO")]
    public class OptionsPipelineTests
    {
        private const string OptionsDocument = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.20"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."">
    <Configuration name=""Debug"" platform=""Any CPU"">
      <Options>
        <CompilerDefines>TRACE</CompilerDefines>
        <OptimizeCode>false</OptimizeCode>
        <DebugInformation>true</DebugInformation>
        <WarningLevel>4</WarningLevel>
        <SuppressWarnings>MYWARN01</SuppressWarnings>
        <AllowUnsafe>true</AllowUnsafe>
      </Options>
    </Configuration>
    <Configuration name=""Release"" platform=""Any CPU"">
      <Options>
        <OptimizeCode>true</OptimizeCode>
        <DebugInformation>false</DebugInformation>
      </Options>
    </Configuration>
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"">
        <Options>
          <WarningLevel>1</WarningLevel>
        </Options>
      </Configuration>
    </Project>
  </Solution>
</Prebuild>";

        private static string WriteTempDocument(string xml)
        {
            string tempFile = Path.GetTempFileName() + ".xml";
            File.WriteAllText(tempFile, xml);
            return tempFile;
        }

        [Fact]
        public void TestOptionsPopulateAtSolutionAndProjectLevel()
        {
            // Nullable model members: absent-from-source stays null, stated values populate.
            string tempFile = WriteTempDocument(OptionsDocument);
            try
            {
                var parser = new Parser();
                var definition = parser.Parse(tempFile);

                var solution = Assert.Single(definition.Solutions);
                Assert.Equal(2, solution.Configurations.Count);

                var debug = solution.Configurations.First(c => c.Name == "Debug");
                Assert.Equal("TRACE", debug.Options.CompilerDefines);
                Assert.Equal("false", debug.Options.OptimizeCode);
                Assert.Equal("true", debug.Options.DebugInformation);
                Assert.Equal("4", debug.Options.WarningLevel);
                Assert.Equal("MYWARN01", debug.Options.SuppressWarnings);
                Assert.Equal("true", debug.Options.AllowUnsafe);

                var release = solution.Configurations.First(c => c.Name == "Release");
                Assert.Equal("true", release.Options.OptimizeCode);
                Assert.Equal("false", release.Options.DebugInformation);
                // Absent options remain null (input fidelity), not defaulted.
                Assert.Null(release.Options.CompilerDefines);
                Assert.Null(release.Options.WarningLevel);

                var project = Assert.Single(solution.Projects);
                var projDebug = Assert.Single(project.Configurations);
                Assert.Equal("Debug", projDebug.Name);
                Assert.Equal("1", projDebug.Options.WarningLevel);
                // Project-level options that are absent stay null.
                Assert.Null(projDebug.Options.OptimizeCode);
            }
            finally
            {
                File.Delete(tempFile);
            }
        }

        [Fact]
        public void TestUnknownOptionElementIsWarnedNotSilentlyDropped()
        {
            string xmlContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."">
    <Configuration name=""Release"" platform=""Any CPU"">
      <Options>
        <BogusLegacyOption>true</BogusLegacyOption>
      </Options>
    </Configuration>
    <Project name=""MyApp"" path=""."" />
  </Solution>
</Prebuild>";

            string tempFile = WriteTempDocument(xmlContent);
            var originalOut = Console.Out;
            var captured = new StringWriter();
            try
            {
                Console.SetOut(captured);
                var parser = new Parser();
                parser.Parse(tempFile);
            }
            finally
            {
                Console.SetOut(originalOut);
                File.Delete(tempFile);
            }

            string output = captured.ToString();
            Assert.Contains("BogusLegacyOption", output);
            Assert.Contains("WARNING", output);
        }

        [Fact]
        public void TestGeneratedCsprojHonorsOptions()
        {
            // End-to-end: parse a prebuild document, generate, inspect the csproj.
            string tempFile = WriteTempDocument(OptionsDocument);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-options-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(rootDir);
            try
            {
                var parser = new Parser();
                var definition = parser.Parse(tempFile);

                var generator = new Generator(rootDir);
                generator.Generate(definition);

                string csprojPath = Path.Combine(rootDir, "MyApp.csproj");
                Assert.True(File.Exists(csprojPath), $"Generated csproj not found at {csprojPath}");
                string xml = File.ReadAllText(csprojPath);

                // Configuration-conditional groups were emitted for Debug and Release.
                Assert.Contains("'$(Configuration)' == 'Debug'", xml);
                Assert.Contains("'$(Configuration)' == 'Release'", xml);

                // Honored mappings: OptimizeCode->Optimize, DebugInformation->DebugType,
                // CompilerDefines->DefineConstants, WarningLevel, AllowUnsafe->AllowUnsafeBlocks.
                Assert.Contains("<Optimize>false</Optimize>", xml);
                Assert.Contains("<Optimize>true</Optimize>", xml);
                Assert.Contains("<DebugType>portable</DebugType>", xml);
                Assert.Contains("<DebugType>none</DebugType>", xml);
                Assert.Contains("TRACE", xml);
                Assert.Contains("<AllowUnsafeBlocks>true</AllowUnsafeBlocks>", xml);

                // SuppressWarnings unions with the DefaultNoWarn baseline.
                Assert.Contains("MYWARN01", xml);
                Assert.Contains("NoWarn", xml);

                // Project-level WarningLevel=1 overrides solution-level 4 for Debug;
                // Release inherits the solution-level value (4 is the only stated Release
                // WarningLevel here... actually absent, so no WarningLevel for Release).
                Assert.Contains("<WarningLevel>1</WarningLevel>", xml);
            }
            finally
            {
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
                File.Delete(tempFile);
            }
        }
    }
}