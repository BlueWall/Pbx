using System;
using System.IO;
using System.Linq;
using Pbx.Core;
using Pbx.Core.Model;
using Xunit;

namespace Pbx.Core.Tests
{
    public class ParserTests
    {
        [Fact]
        public void TestPublishProfilesParsing()
        {
            // Create a simple prebuild.xml with publish profiles
            string xmlContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.21"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd"">
  <PublishProfiles>
    <Profile name=""Release"" outputDirectory=""bin/Release"" excludeGlobs=""*.pdb;*.xml"" trimBinaries=""true"">
      <IncludeProject name=""MyApp"" />
      <ConfigAnchor source=""appsettings.json"" target=""appsettings.Release.json"" />
    </Profile>
  </PublishProfiles>
  
  <Solution name=""Default"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <PackageReference Include=""Microsoft.NET.Sdk"" Version=""8.0.100"" />
    </Project>
  </Solution>
</Prebuild>";

            string tempFile = Path.GetTempFileName() + ".xml";
            File.WriteAllText(tempFile, xmlContent);

            try
            {
                var parser = new Parser();
                var definition = parser.Parse(tempFile);
                
                Assert.NotNull(definition.PublishProfiles);
                Assert.Single(definition.PublishProfiles);
                
                var profile = definition.PublishProfiles[0];
                Assert.Equal("Release", profile.Name);
                Assert.Equal("bin/Release", profile.OutputDirectory);
                Assert.Equal("*.pdb;*.xml", profile.ExcludeGlobs);
                Assert.True(profile.TrimBinaries);
                
                Assert.Single(profile.IncludeProjects);
                Assert.Equal("MyApp", profile.IncludeProjects[0].Name);
                
                Assert.Single(profile.ConfigAnchors);
                Assert.Equal("appsettings.json", profile.ConfigAnchors[0].Source);
                Assert.Equal("appsettings.Release.json", profile.ConfigAnchors[0].Target);
            }
            finally
            {
                File.Delete(tempFile);
            }
        }

        [Fact]
        public void TestBasicParsing()
        {
            string xmlContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.21"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd"">
  <Solution name=""Default"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <PackageReference Include=""Microsoft.NET.Sdk"" Version=""8.0.100"" />
    </Project>
  </Solution>
</Prebuild>";

            string tempFile = Path.GetTempFileName() + ".xml";
            File.WriteAllText(tempFile, xmlContent);

            try
            {
                var parser = new Parser();
                var definition = parser.Parse(tempFile);
                
                Assert.NotNull(definition.Solutions);
                Assert.Single(definition.Solutions);
                Assert.Single(definition.Solutions[0].Projects);
                Assert.Equal("MyApp", definition.Solutions[0].Projects[0].Name);
            }
            finally
            {
                File.Delete(tempFile);
            }
        }
        [Fact]
        public void TestLegacyUseCommonOutputDirectoryWarning()
        {
            // Audit F2: UseCommonOutputDirectory is a legacy option intentionally not
            // emitted in SDK-style generation. The parser must surface it explicitly
            // rather than drop it silently.
            string xmlContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.21"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd"">
  <Solution name=""Default"">
    <Configuration name=""Release"" platform=""Any CPU"">
      <Options>
        <UseCommonOutputDirectory>true</UseCommonOutputDirectory>
      </Options>
    </Configuration>
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <PackageReference Include=""Microsoft.NET.Sdk"" Version=""8.0.100"" />
    </Project>
  </Solution>
</Prebuild>";

            string tempFile = Path.GetTempFileName() + ".xml";
            File.WriteAllText(tempFile, xmlContent);

            var originalOut = Console.Out;
            var captured = new StringWriter();
            try
            {
                Console.SetOut(captured);
                var parser = new Parser();
                var definition = parser.Parse(tempFile);

                Assert.NotNull(definition.Solutions);
                Assert.Single(definition.Solutions);
            }
            finally
            {
                Console.SetOut(originalOut);
                File.Delete(tempFile);
            }

            string output = captured.ToString();
            Assert.Contains("UseCommonOutputDirectory", output);
            Assert.Contains("WARNING", output);
        }
        [Fact]
        public void TestSchemaContractTemplateParsesEndToEnd()
        {
            // Audit F3 / decision-001: documents Pbx creates itself must always parse.
            string xmlContent = SchemaContract.CreateTemplateXml();

            string tempFile = Path.GetTempFileName() + ".xml";
            File.WriteAllText(tempFile, xmlContent);

            try
            {
                var parser = new Parser();
                var definition = parser.Parse(tempFile);

                Assert.NotNull(definition.Solutions);
                Assert.Single(definition.Solutions);
            }
            finally
            {
                File.Delete(tempFile);
            }
        }

        [Fact]
        public void TestSchemaVersionMismatchErrorListsAvailableVersions()
        {
            // decision-001: strict matching. The failure message must be
            // self-documenting: it names the embedded schema version(s).
            string xmlContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""9.99"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd"">
  <Solution name=""Default"" />
</Prebuild>";

            string tempFile = Path.GetTempFileName() + ".xml";
            File.WriteAllText(tempFile, xmlContent);

            try
            {
                var parser = new Parser();
                var ex = Assert.Throws<FileNotFoundException>(() => parser.Parse(tempFile));
                Assert.Contains("9.99", ex.Message);
                foreach (var v in Parser.AvailableSchemaVersions)
                    Assert.Contains(v, ex.Message);
            }
            finally
            {
                File.Delete(tempFile);
            }
        }

        [Fact]
        public void TestAvailableSchemaVersionsIncludesShippedSchema()
        {
            Assert.Contains(SchemaContract.Version, Parser.AvailableSchemaVersions);
        }

        [Fact]
        public void TestSchemaViolatingDocumentIsRejectedWithDiagnostics()
        {
            // Audit F6 / TASK-006 (decision-001): a versioned document is held to the
            // embedded schema contract. An unknown <Options> child element is a schema
            // violation and must be rejected with diagnostics naming the document.
            string xmlContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.21"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd"">
  <Solution name=""Default"" activeConfig=""Release"">
    <Configuration name=""Debug"" platform=""Any CPU"">
      <Options>
        <BogusLegacyOption>true</BogusLegacyOption>
      </Options>
    </Configuration>
    <Project name=""MyApp"" path=""."">
      <Configuration name=""Debug"" platform=""Any CPU"" />
    </Project>
  </Solution>
</Prebuild>";

            string tempFile = Path.GetTempFileName() + ".xml";
            File.WriteAllText(tempFile, xmlContent);

            try
            {
                var parser = new Parser();
                var ex = Assert.Throws<SchemaValidationException>(() => parser.Parse(tempFile));
                Assert.Equal(tempFile, ex.FilePath);
                Assert.Equal("1.21", ex.SchemaVersion);
                Assert.NotEmpty(ex.Errors);
                Assert.Contains(tempFile, ex.Message);
            }
            finally
            {
                File.Delete(tempFile);
            }
        }
    }
}