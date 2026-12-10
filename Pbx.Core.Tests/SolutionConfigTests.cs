using System;
using System.IO;
using System.Linq;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// TASK-012 / audit H3: .sln solution configurations must be derived from the
    /// document's Configuration set, not hardcoded Debug/Release pairs.
    /// </summary>
    public class SolutionConfigTests
    {
        private static string GenerateSln(string xml)
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "pbx-sln-test-" + Guid.NewGuid() + ".xml");
            File.WriteAllText(tempFile, xml);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-sln-gen-" + Guid.NewGuid());
            Directory.CreateDirectory(rootDir);
            try
            {
                var parser = new Parser();
                var definition = parser.Parse(tempFile);
                var generator = new Generator(rootDir);
                generator.Generate(definition);
                string slnPath = Path.Combine(rootDir, "Default.sln");
                Assert.True(File.Exists(slnPath), "Generated Default.sln not found");
                return File.ReadAllText(slnPath);
            }
            finally
            {
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
                File.Delete(tempFile);
            }
        }

        private const string StandardDocument = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.20"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Configuration name=""Release"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."" type=""Library"">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <Configuration name=""Release"" platform=""Any CPU"" />
    </Project>
  </Solution>
</Prebuild>";

        [Fact]
        public void TestSolutionConfigurationsDeriveFromDocument()
        {
            string sln = GenerateSln(StandardDocument);
            Assert.Contains("\t\tDebug|Any CPU = Debug|Any CPU", sln);
            Assert.Contains("\t\tRelease|Any CPU = Release|Any CPU", sln);
            // Exactly two solution-level configuration mappings, Debug first (document order).
            var solLines = sln.Split('\n')
                .Where(l => l.Contains("= Debug|Any CPU") || l.Contains("= Release|Any CPU"))
                .Where(l => !l.Contains(".ActiveCfg") && !l.Contains(".Build.0"))
                .ToList();
            Assert.Equal(2, solLines.Count);
            Assert.Contains("Debug", solLines[0]);
            Assert.Contains("Release", solLines[1]);
            // Per-project mappings exist for both configurations.
            Assert.Contains(".Debug|Any CPU.ActiveCfg = Debug|Any CPU", sln);
            Assert.Contains(".Release|Any CPU.ActiveCfg = Release|Any CPU", sln);
        }

        [Fact]
        public void TestCustomConfigurationNameAppearsInSolution()
        {
            string doc = StandardDocument.Replace(
                "      <Configuration name=\"Release\" platform=\"Any CPU\" />",
                "      <Configuration name=\"Release\" platform=\"Any CPU\" />\n      <Configuration name=\"Staging\" platform=\"Any CPU\" />");
            string sln = GenerateSln(doc);
            Assert.Contains("\t\tStaging|Any CPU = Staging|Any CPU", sln);
            Assert.Contains(".Staging|Any CPU.ActiveCfg = Staging|Any CPU", sln);
            Assert.Contains(".Staging|Any CPU.Build.0 = Staging|Any CPU", sln);
        }

        [Fact]
        public void TestPlatformAttributeFlowsIntoSolutionKeys()
        {
            string doc = StandardDocument.Replace("platform=\"Any CPU\"", "platform=\"x64\"");
            string sln = GenerateSln(doc);
            Assert.Contains("\t\tDebug|x64 = Debug|x64", sln);
            Assert.Contains("\t\tRelease|x64 = Release|x64", sln);
            Assert.Contains(".Debug|x64.ActiveCfg = Debug|x64", sln);
        }
    }
}
