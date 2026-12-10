using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// TASK-009: Match copy semantics (copyToOutput / preservePath / linkPath)
    /// from prebuild.xml through the parser model into generated SDK project
    /// output. Every declared attribute is honored or explicitly warned.
    /// </summary>
    [Collection("ConsoleIO")]
    public class CopySemanticsTests
    {
        private static string WriteTempDocument(string xml)
        {
            string file = Path.Combine(Path.GetTempPath(), "pbx-copy-test-" + Guid.NewGuid().ToString("N") + ".xml");
            File.WriteAllText(file, xml);
            return file;
        }

        private static string GenerateAndReadCsproj(string xml, string projectName, out string capturedConsole)
        {
            string tempFile = WriteTempDocument(xml);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-copy-gen-" + Guid.NewGuid().ToString("N"));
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
                return File.ReadAllText(csprojPath);
            }
            finally
            {
                capturedConsole = captured.ToString();
                Console.SetOut(originalOut);
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
                File.Delete(tempFile);
            }
        }

        private static List<string> AttributeValues(string csprojXml, string itemName, string metaName)
        {
            var results = new List<string>();
            // The MSBuild object model may serialize item metadata either as an
            // attribute or as a child element; accept both forms.
            foreach (Match m in Regex.Matches(csprojXml, "<" + itemName + " [^>]*?" + metaName + "=\"([^\"]*)\""))
            {
                results.Add(m.Groups[1].Value);
            }
            foreach (Match m in Regex.Matches(csprojXml, "<" + metaName + ">([^<]*)</" + metaName + ">"))
            {
                results.Add(m.Groups[1].Value);
            }
            return results;
        }

        [Fact]
        public void TestCopyToOutputProducesCopyToOutputDirectoryMetadata()
        {
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <Files>
        <Match buildAction=""Content"" path=""Assets"" pattern=""*.ini"" recurse=""true"" copyToOutput=""PreserveNewest"" />
        <Match buildAction=""Content"" path=""Config"" pattern=""*.json"" copyToOutput=""Always"" />
      </Files>
    </Project>
  </Solution>
</Prebuild>";

            string xmlOut = GenerateAndReadCsproj(xml, "MyApp", out string console);
            Assert.DoesNotContain("WARNING", console);

            List<string> copyValues = AttributeValues(xmlOut, "Content", "CopyToOutputDirectory");
            Assert.Contains("PreserveNewest", copyValues);
            Assert.Contains("Always", copyValues);
        }

        [Fact]
        public void TestPreservePathAndLinkPathShapeTargetPath()
        {
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <Files>
        <Match buildAction=""Content"" path=""Assets"" pattern=""*.ini"" recurse=""true"" copyToOutput=""PreserveNewest"" preservePath=""true"" />
        <Match buildAction=""Content"" path=""Plugins"" pattern=""*.dll"" copyToOutput=""PreserveNewest"" linkPath=""components"" />
      </Files>
    </Project>
  </Solution>
</Prebuild>";

            string xmlOut = GenerateAndReadCsproj(xml, "MyApp", out string console);
            Assert.DoesNotContain("WARNING", console);

            List<string> targetPaths = AttributeValues(xmlOut, "Content", "TargetPath");
            Assert.Contains("%(RecursiveDir)%(Filename)%(Extension)", targetPaths);
            Assert.Contains("components/%(RecursiveDir)%(Filename)%(Extension)", targetPaths);
        }

        [Fact]
        public void TestInvalidCopyToOutputWarnsAndFallsBackToNever()
        {
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <Files>
        <Match buildAction=""Content"" path=""Assets"" pattern=""*.ini"" copyToOutput=""Bogus"" />
      </Files>
    </Project>
  </Solution>
</Prebuild>";

            string xmlOut = GenerateAndReadCsproj(xml, "MyApp", out string console);
            Assert.Contains("Invalid copyToOutput value 'Bogus'", console);
            Assert.Empty(AttributeValues(xmlOut, "Content", "CopyToOutputDirectory"));
        }

        [Fact]
        public void TestCopySemanticsOnCompileWarnsAndAreIgnored()
        {
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <Files>
        <Match path=""Client"" pattern=""*.cs"" recurse=""true"" copyToOutput=""Always"" />
      </Files>
    </Project>
  </Solution>
</Prebuild>";

            string xmlOut = GenerateAndReadCsproj(xml, "MyApp", out string console);
            Assert.Contains("have no effect for build action 'Compile'", console);
            Assert.Empty(AttributeValues(xmlOut, "Content", "CopyToOutputDirectory"));
            Assert.Empty(AttributeValues(xmlOut, "Compile", "CopyToOutputDirectory"));
        }

        [Fact]
        public void TestPreservePathWithoutCopyToOutputWarns()
        {
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <Files>
        <Match buildAction=""Content"" path=""Assets"" pattern=""*.ini"" preservePath=""true"" />
      </Files>
    </Project>
  </Solution>
</Prebuild>";

            string xmlOut = GenerateAndReadCsproj(xml, "MyApp", out string console);
            Assert.Contains("preservePath/linkPath require copyToOutput", console);
            Assert.Empty(AttributeValues(xmlOut, "Content", "TargetPath"));
        }

        [Fact]
        public void TestDocumentsWithoutCopyAttributesKeepHistoricalBehavior()
        {
            // Regression guard: Link-only matches keep the historical
            // CopyToOutputDirectory=PreserveNewest default; plain documents
            // gain nothing new.
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <Files>
        <Match buildAction=""Content"" path=""LinkSrc"" pattern=""*.txt""><Link>linked/data.txt</Link></Match>
        <Match buildAction=""Content"" path=""Assets"" pattern=""*.ini"" />
      </Files>
    </Project>
  </Solution>
</Prebuild>";

            string xmlOut = GenerateAndReadCsproj(xml, "MyApp", out string console);
            Assert.DoesNotContain("WARNING", console);

            List<string> copyValues = AttributeValues(xmlOut, "Content", "CopyToOutputDirectory");
            Assert.Single(copyValues); // only the Link-bearing item copies
            Assert.All(copyValues, v => Assert.Equal("PreserveNewest", v));
            Assert.Empty(AttributeValues(xmlOut, "Content", "TargetPath"));
        }
    }
}
