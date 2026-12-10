using System;
using System.IO;
using System.Text.RegularExpressions;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// TASK-010 / audit H1: TargetFramework must be derived from the document's
    /// frameworkVersion attribute, not a hardcoded constant. Missing or invalid
    /// values warn once and fall back to net8.0.
    /// </summary>
    [Collection("ConsoleIO")]
    public class TfmTests
    {
        private static (string csproj, string captured) Generate(string xml, string projectName = "MyApp")
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "pbx-tfm-test-" + Guid.NewGuid().ToString("N") + ".xml");
            File.WriteAllText(tempFile, xml);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-tfm-gen-" + Guid.NewGuid().ToString("N"));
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

        private static string TargetFrameworkOf(string csproj)
        {
            var m = Regex.Match(csproj, "<TargetFramework>([^<]*)</TargetFramework>");
            Assert.True(m.Success, "TargetFramework property not found in generated csproj");
            return m.Groups[1].Value;
        }

        [Fact]
        public void TestFrameworkVersionNet8_0ProducesNet8_0()
        {
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
    </Project>
  </Solution>
</Prebuild>";
            var (csproj, captured) = Generate(xml);
            Assert.Equal("net8.0", TargetFrameworkOf(csproj));
            Assert.DoesNotContain("WARNING", captured);
        }

        [Fact]
        public void TestFrameworkVersionIsDocumentDriven()
        {
            // Proves the TFM comes from the document, not a hardcoded constant.
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net9_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
    </Project>
  </Solution>
</Prebuild>";
            var (csproj, captured) = Generate(xml);
            Assert.Equal("net9.0", TargetFrameworkOf(csproj));
            Assert.DoesNotContain("WARNING", captured);
        }

        [Fact]
        public void TestMissingFrameworkVersionWarnsAndFallsBack()
        {
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
    </Project>
  </Solution>
</Prebuild>";
            var (csproj, captured) = Generate(xml);
            Assert.Equal("net8.0", TargetFrameworkOf(csproj));
            Assert.Contains("frameworkVersion is not declared", captured);
            // Warn once per generation run, not once per project.
            int count = 0; int idx = 0;
            while ((idx = captured.IndexOf("WARNING: frameworkVersion", idx)) >= 0) { count++; idx += 1; }
            Assert.Equal(1, count);
        }

        [Fact]
        public void TestInvalidFrameworkVersionWarnsAndFallsBack()
        {
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""not a tfm!!"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
    </Project>
  </Solution>
</Prebuild>";
            var (csproj, captured) = Generate(xml);
            Assert.Equal("net8.0", TargetFrameworkOf(csproj));
            Assert.Contains("not a recognizable target framework moniker", captured);
        }
    }
}
