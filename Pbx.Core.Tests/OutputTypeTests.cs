using System;
using System.IO;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// TASK-011 / audit H2: document Options/OutputType must be honored in the
    /// generated csproj (per-configuration conditional group) or explicitly
    /// warned - never silently dropped.
    /// </summary>
    [Collection("ConsoleIO")]
    public class OutputTypeTests
    {
        private static (string csproj, string captured) Generate(string xml, string projectName = "MyApp")
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "pbx-otype-test-" + Guid.NewGuid() + ".xml");
            File.WriteAllText(tempFile, xml);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-otype-gen-" + Guid.NewGuid());
            Directory.CreateDirectory(rootDir);
            var originalOut = Console.Out;
            var captured = new StringWriter();
            try
            {
                Console.SetOut(captured);
                var parser = new Parser();
                var definition = parser.Parse(tempFile);
                var generator = new Generator(rootDir);
                generator.Generate(definition);
                string csprojPath = Path.Combine(rootDir, projectName + ".csproj");
                Assert.True(File.Exists(csprojPath), "Generated csproj not found at " + csprojPath);
                return (File.ReadAllText(csprojPath), captured.ToString());
            }
            finally
            {
                Console.SetOut(originalOut);
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
                File.Delete(tempFile);
            }
        }

        private const string ValidDocumentTemplate = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.20"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."" type=""Library"">
      <Configuration name=""Debug"" platform=""Any CPU"">
        <Options>
          <OutputType>OUTPUTTYPE_VALUE</OutputType>
        </Options>
      </Configuration>
    </Project>
  </Solution>
</Prebuild>";

        private static string DocumentWithOutputType(string value) =>
            ValidDocumentTemplate.Replace("OUTPUTTYPE_VALUE", value);

        [Fact]
        public void TestDocumentOutputTypeOptionIsHonoredPerConfiguration()
        {
            var (csproj, captured) = Generate(DocumentWithOutputType("Exe"));
            // Main group carries the Project@type-derived value; the Debug-conditional
            // group carries the document-declared one.
            Assert.Contains("<OutputType>Library</OutputType>", csproj);
            Assert.Contains("<OutputType>Exe</OutputType>", csproj);
            int debugGroup = csproj.IndexOf("'$(Configuration)' == 'Debug'");
            int exeOutput = csproj.IndexOf("<OutputType>Exe</OutputType>");
            Assert.True(debugGroup >= 0, "Debug-conditional PropertyGroup missing");
            Assert.True(exeOutput > debugGroup, "OutputType Exe must appear inside the Debug-conditional group");
            Assert.DoesNotContain("WARNING", captured);
        }

        [Fact]
        public void TestDocumentWithoutOutputTypeOptionKeepsTypeDerivedBehavior()
        {
            var (csproj, captured) = Generate(ValidDocumentTemplate.Replace("<OutputType>OUTPUTTYPE_VALUE</OutputType>", ""));
            // Exactly one OutputType (main group, derived from Project@type=Library);
            // no conditional OutputType is invented.
            int first = csproj.IndexOf("<OutputType>");
            int second = csproj.IndexOf("<OutputType>", first + 1);
            Assert.True(first >= 0, "main-group OutputType missing");
            Assert.True(second < 0, "no conditional OutputType expected when the option is absent");
            Assert.DoesNotContain("WARNING", captured);
        }

        [Fact]
        public void TestInvalidOutputTypeOptionWarnsAndFallsBack()
        {
            var (csproj, captured) = Generate(DocumentWithOutputType("Executable"));
            Assert.Contains("WARNING", captured);
            Assert.Contains("not a recognized MSBuild OutputType", captured);
            // Fallback: the main-group Project@type-derived value stands alone.
            int first = csproj.IndexOf("<OutputType>");
            int second = csproj.IndexOf("<OutputType>", first + 1);
            Assert.True(first >= 0);
            Assert.True(second < 0, "invalid option must not add a conditional OutputType");
            Assert.Contains("<OutputType>Library</OutputType>", csproj);
        }

        [Fact]
        public void TestOutputTypeMatchingIsCaseInsensitive()
        {
            var (csproj, captured) = Generate(DocumentWithOutputType("exe"));
            Assert.Contains("<OutputType>Exe</OutputType>", csproj);
            Assert.DoesNotContain("WARNING", captured);
        }
    }
}
