using System;
using System.IO;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// Document-driven C# language version (Options/LangVersion) must round-trip:
    /// a declared value reaches the generated csproj, and an absent value is never
    /// invented. OpenSim test sources bind the classic NUnit API through the legacy
    /// shim, a binding path only the C# 14 compiler resolves; under the net8.0
    /// default (C# 12) those call sites fail with CS9202. Keeping LangVersion
    /// document-driven (rather than TFM-implicit) is what lets the same document
    /// build test projects on net8.0 through net10.0.
    /// </summary>
    [Collection("ConsoleIO")]
    public class LangVersionTests
    {
        private static (string csproj, string captured) Generate(string xml, string projectName = "MyApp")
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "pbx-langversion-test-" + Guid.NewGuid() + ".xml");
            File.WriteAllText(tempFile, xml);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-langversion-gen-" + Guid.NewGuid());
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
          <LangVersion>LANGVERSION_VALUE</LangVersion>
        </Options>
      </Configuration>
    </Project>
  </Solution>
</Prebuild>";

        private static string DocumentWithLangVersion(string value) =>
            ValidDocumentTemplate.Replace("LANGVERSION_VALUE", value);

        [Fact]
        public void TestDocumentLangVersionOptionIsHonored()
        {
            var (csproj, captured) = Generate(DocumentWithLangVersion("14"));
            Assert.Contains("<LangVersion>14</LangVersion>", csproj);
            Assert.DoesNotContain("WARNING", captured);
        }

        [Fact]
        public void TestDocumentWithoutLangVersionOptionInventsNoElement()
        {
            var (csproj, captured) = Generate(
                ValidDocumentTemplate.Replace("<LangVersion>LANGVERSION_VALUE</LangVersion>", ""));
            // No document-declared language version => the generator must not fabricate one.
            Assert.DoesNotContain("<LangVersion>", csproj);
            Assert.DoesNotContain("WARNING", captured);
        }

        [Fact]
        public void TestSolutionLevelLangVersionPropagatesToProject()
        {
            // Solution-level Configuration Options supply the fallback (Resolve order:
            // project value, then solution value). The project declares none here.
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.20"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"">
      <Options>
        <LangVersion>14</LangVersion>
      </Options>
    </Configuration>
    <Project name=""MyApp"" path=""."" type=""Library"">
      <Configuration name=""Debug"" platform=""Any CPU"" />
    </Project>
  </Solution>
</Prebuild>";
            var (csproj, captured) = Generate(xml);
            Assert.Contains("<LangVersion>14</LangVersion>", csproj);
            Assert.DoesNotContain("WARNING", captured);
        }
    }
}