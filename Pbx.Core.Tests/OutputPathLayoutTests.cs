using System;
using System.IO;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// decision-004 (option a): document-declared Options/OutputPath must be
    /// honored in the generated csproj - the document's layout wins over the
    /// main-group per-project bin/ default, and absent values keep the default.
    /// </summary>
    [Collection("ConsoleIO")]
    public class OutputPathLayoutTests
    {
        private static (string csproj, string captured) Generate(string xml, string projectName = "MyApp", string relDir = "")
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "pbx-opath-test-" + Guid.NewGuid() + ".xml");
            File.WriteAllText(tempFile, xml);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-opath-gen-" + Guid.NewGuid());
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
                string csprojPath = Path.Combine(rootDir, relDir, projectName + ".csproj");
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

        private const string Template = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.20"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."" type=""Exe"">
      <Configuration name=""Debug"" platform=""Any CPU"">
        <Options>
          <OutputPath>OUTPUTPATH_VALUE</OutputPath>
        </Options>
      </Configuration>
    </Project>
  </Solution>
</Prebuild>";

        private static string Document(string outputPath) =>
            Template.Replace("OUTPUTPATH_VALUE", outputPath);

        private static string NoOptionDocument() =>
            Template.Replace("        <Options>\n          <OutputPath>OUTPUTPATH_VALUE</OutputPath>\n        </Options>\n", "");

        [Fact]
        public void DeclaredOutputPath_IsHonoredInGeneratedProject()
        {
            var (csproj, captured) = Generate(Document("../../bin/"));
            // The document's value reaches the generated project - mirrored into
            // both OutputPath and OutDir (OutDir is the effective output property
            // in SDK-style; the main group presets OutDir=bin/ which would
            // otherwise win).
            Assert.Contains("<OutputPath>../../bin/</OutputPath>", csproj);
            Assert.Contains("<OutDir>../../bin/</OutDir>", csproj);
            // ...inside a configuration-conditional group (after the main group,
            // so MSBuild evaluation order lets it override the bin/ default).
            int mainIdx = csproj.IndexOf("<OutputPath>bin/</OutputPath>");
            int declaredIdx = csproj.IndexOf("<OutputPath>../../bin/</OutputPath>");
            Assert.True(mainIdx >= 0, "main-group bin/ default missing");
            Assert.True(declaredIdx > mainIdx, "declared OutputPath must follow the main group");
            // And the unmodeled-option warning no longer fires for it.
            Assert.DoesNotContain("WARNING: <OutputPath>", captured);
        }

        [Fact]
        public void AbsentOutputPath_KeepsMainGroupDefault()
        {
            var (csproj, captured) = Generate(NoOptionDocument());
            Assert.Contains("<OutputPath>bin/</OutputPath>", csproj);
            Assert.Contains("<OutDir>bin/</OutDir>", csproj);
            // No configuration-conditional OutputPath/OutDir was invented.
            Assert.DoesNotContain("../../bin/", csproj);
            Assert.DoesNotContain("WARNING: <OutputPath>", captured);
        }

        [Fact]
        public void SolutionLevelOutputPath_FallsBackAndProjectOverrides()
        {
            const string doc = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.20"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"">
      <Options>
        <OutputPath>../../common/</OutputPath>
      </Options>
    </Configuration>
    <Project name=""MyApp"" path=""."" type=""Exe"">
      <Configuration name=""Debug"" platform=""Any CPU"">
        <Options>
          <OutputPath>../../../bin/</OutputPath>
        </Options>
      </Configuration>
    </Project>
    <Project name=""Other"" path=""Other"" type=""Library"">
      <Configuration name=""Debug"" platform=""Any CPU"" />
    </Project>
  </Solution>
</Prebuild>";
            var (csproj, _) = Generate(doc, "MyApp");
            Assert.Contains("<OutputPath>../../../bin/</OutputPath>", csproj);

            var (other, _) = Generate(doc, "Other", "Other");
            // Projects without a declaration inherit the solution-level value.
            Assert.Contains("<OutputPath>../../common/</OutputPath>", other);
        }

        [Fact]
        public void LegacyCommonBinLayout_GeneratesWithoutOutputPathWarning()
        {
            // The exact OpenSim pattern: 142 document values, legacy common-bin
            // relative layout, must now generate silently (warning retired).
            var (csproj, captured) = Generate(Document("../../../bin/"));
            Assert.Contains("<OutputPath>../../../bin/</OutputPath>", csproj);
            Assert.Contains("<OutDir>../../../bin/</OutDir>", csproj);
            Assert.DoesNotContain("WARNING: <OutputPath>", captured);
        }
    }
}
