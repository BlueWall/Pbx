using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// TASK-008: &lt;Exclude&gt; declarations under &lt;Match&gt; elements must be
    /// reflected in the generated csproj as Remove entries - never silently dropped.
    /// Compile-type excludes merge into the project's Compile Remove list; non-Compile
    /// build actions emit their own &lt;ItemType Remove="..."&gt; group.
    /// </summary>
    public class FilesExcludeTests
    {
        private static string WriteTempDocument(string xml)
        {
            string file = Path.Combine(Path.GetTempPath(), "pbx-exclude-test-" + Guid.NewGuid().ToString("N") + ".xml");
            File.WriteAllText(file, xml);
            return file;
        }

        private static string GenerateAndReadCsproj(string xml, string projectName)
        {
            string tempFile = WriteTempDocument(xml);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-exclude-gen-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(rootDir);
            try
            {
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
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
                File.Delete(tempFile);
            }
        }

        private static List<string> RemoveEntries(string csprojXml, string itemType)
        {
            var m = Regex.Match(csprojXml, "<" + itemType + " Remove=\"([^\"]*)\"");
            Assert.True(m.Success, itemType + " Remove attribute not found in generated csproj");
            return new List<string>(m.Groups[1].Value.Split(';'));
        }

        [Fact]
        public void TestCompileTypeMatchExcludesMergeIntoCompileRemove()
        {
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd"">
  <Solution name=""Default"" path=""."">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <Files>
        <Match path=""Client"" pattern=""*.cs"" recurse=""true"">
          <Exclude name=""obj"" pattern=""obj"" />
          <Exclude name=""Tests"" pattern=""Tests"" />
        </Match>
        <Match path=""."" pattern=""*.cs"" recurse=""true"">
          <Exclude name=""generated"" pattern=""generated/*.g.cs"" />
        </Match>
      </Files>
    </Project>
  </Solution>
</Prebuild>";

            string xmlOut = GenerateAndReadCsproj(xml, "MyApp");
            List<string> removes = RemoveEntries(xmlOut, "Compile");

            // Bare-name excludes are scoped to the owning Match path: the entry itself
            // and everything beneath it.
            Assert.True(removes.Contains("Client/obj"), "Client/obj missing; got: " + string.Join(";", removes));
            Assert.True(removes.Contains("Client/obj/**"), "Client/obj/** missing; got: " + string.Join(";", removes));
            Assert.True(removes.Contains("Client/Tests/**"), "Client/Tests/** missing; got: " + string.Join(";", removes));

            // A wildcard pattern passes through as a scoped MSBuild glob (no /** appended).
            Assert.True(removes.Contains("generated/*.g.cs"), "generated/*.g.cs missing; got: " + string.Join(";", removes));
            Assert.True(!removes.Contains("generated/*.g.cs/**"), "wildcard pattern must not gain a /** suffix");

            // The Pbx baseline is preserved alongside document-declared excludes.
            Assert.True(removes.Contains("obj/**"), "baseline obj/** missing; got: " + string.Join(";", removes));
            Assert.True(removes.Contains("Tests/**"), "baseline Tests/** missing; got: " + string.Join(";", removes));
        }

        [Fact]
        public void TestEmbeddedResourceMatchExcludesEmitRemoveGroup()
        {
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd"">
  <Solution name=""Default"" path=""."">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <Files>
        <Match buildAction=""EmbeddedResource"" path=""Resources"" pattern=""*.addin.xml"" recurse=""true"">
          <Exclude name=""internal"" pattern=""internal"" />
        </Match>
      </Files>
    </Project>
  </Solution>
</Prebuild>";

            string xmlOut = GenerateAndReadCsproj(xml, "MyApp");
            List<string> removes = RemoveEntries(xmlOut, "EmbeddedResource");

            Assert.True(removes.Contains("Resources/internal"), "Resources/internal missing; got: " + string.Join(";", removes));
            Assert.True(removes.Contains("Resources/internal/**"), "Resources/internal/** missing; got: " + string.Join(";", removes));
        }

        [Fact]
        public void TestDocumentsWithoutExcludesAreUnchanged()
        {
            // Regression guard: a Match with no Exclude children must not gain
            // spurious Remove entries beyond the Pbx baseline.
            string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd"">
  <Solution name=""Default"" path=""."">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <Files>
        <Match path=""Client"" pattern=""*.cs"" recurse=""true"" />
      </Files>
    </Project>
  </Solution>
</Prebuild>";

            string xmlOut = GenerateAndReadCsproj(xml, "MyApp");
            List<string> removes = RemoveEntries(xmlOut, "Compile");

            Assert.True(!removes.Contains("Client/obj"), "no Exclude declared; Client/obj must not appear");
            Assert.True(!removes.Contains("Client/**"), "no Exclude declared; Client/** must not appear");
            // Baseline entries still present.
            Assert.True(removes.Contains("obj/**"), "baseline obj/** missing; got: " + string.Join(";", removes));
        }
    }
}
