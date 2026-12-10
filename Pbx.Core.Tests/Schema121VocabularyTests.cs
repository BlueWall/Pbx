using System;
using System.IO;
using System.Linq;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// Schema 1.21 / TASK-026: the promoted vocabulary (Match@os with alias
    /// normalization, the Match/&lt;Link&gt; child element, Project/Assets, the
    /// Include element) plus the newly modeled legacy options (PreBuildEvent,
    /// PostBuildEvent, GenerateDocumentation, XmlDocFile, KeyFile).
    /// </summary>
    [Collection("ConsoleIO")]
    public class Schema121VocabularyTests : IDisposable
    {
        private readonly string _sandbox;

        public Schema121VocabularyTests()
        {
            _sandbox = Path.Combine(Path.GetTempPath(), "pbx-121-" + Guid.NewGuid());
            Directory.CreateDirectory(_sandbox);
        }

        public void Dispose()
        {
            try { Directory.Delete(_sandbox, true); } catch (IOException) { }
        }

        /// <summary>A version-1.21 document with the contract namespace.</summary>
        private string WriteDoc121(string body, string fileName = "prebuild.xml",
            string projectConfig = "<Configuration name=\"Debug\" platform=\"Any CPU\" />")
        {
            var file = Path.Combine(_sandbox, fileName);
            File.WriteAllText(file,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<Prebuild version=\"1.21\" xmlns=\"http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd\">\n" +
                "  <Solution name=\"Default\" path=\".\" frameworkVersion=\"net8_0\">\n" +
                "    <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                "    <Project name=\"MyApp\" path=\".\" type=\"Library\">\n" +
                "      " + projectConfig + "\n" +
                body +
                "    </Project>\n" +
                "  </Solution>\n" +
                "</Prebuild>");
            return file;
        }

        /// <summary>Generates the single MyApp.csproj from a document and returns its text.</summary>
        private string GenerateCsproj(string docPath)
        {
            var def = new Parser().Parse(docPath);
            var outDir = Path.Combine(_sandbox, "gen-" + Guid.NewGuid());
            Directory.CreateDirectory(outDir);
            var generator = new Generator(outDir);
            generator.Generate(def);
            return File.ReadAllText(Directory.GetFiles(outDir, "MyApp.csproj", SearchOption.AllDirectories).Single());
        }

        // --- Match@os -----------------------------------------------------------------

        [Fact]
        public void TestMatchOsEmitsConditionalItemGroup()
        {
            var doc = WriteDoc121(
                "      <Files>\n" +
                "        <Match path=\"Src\" pattern=\"*.cs\" buildAction=\"Compile\" os=\"linux\" />\n" +
                "      </Files>\n");

            var csproj = GenerateCsproj(doc);
            Assert.Contains("IsOSPlatform('Linux')", csproj);
        }

        [Fact]
        public void TestMatchOsAliasNormalizesToCanonicalCondition()
        {
            // "unix" is an alias for linux; the canonical condition must still be emitted.
            var doc = WriteDoc121(
                "      <Files>\n" +
                "        <Match path=\"Src\" pattern=\"*.cs\" buildAction=\"Compile\" os=\"unix\" />\n" +
                "      </Files>\n");

            var csproj = GenerateCsproj(doc);
            Assert.Contains("IsOSPlatform('Linux')", csproj);
        }

        [Fact]
        public void TestMatchOsUnknownTokenWarnsAndStaysUnconditional()
        {
            var doc = WriteDoc121(
                "      <Files>\n" +
                "        <Match path=\"Src\" pattern=\"*.cs\" buildAction=\"Compile\" os=\"plan9\" />\n" +
                "      </Files>\n");

            var captured = new StringWriter();
            var original = Console.Out;
            string csproj;
            try
            {
                Console.SetOut(captured);
                csproj = GenerateCsproj(doc);
            }
            finally
            {
                Console.SetOut(original);
            }

            Assert.Contains("not a recognized OS token", captured.ToString());
            Assert.DoesNotContain("IsOSPlatform", csproj);
        }

        [Fact]
        public void TestMatchOsIsRejectedOnVersion120Document()
        {
            // The os attribute is 1.21 vocabulary: a 1.20 document using it is a
            // schema violation (proves the promotion, not a silent widening).
            var file = Path.Combine(_sandbox, "v120.xml");
            File.WriteAllText(file,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<Prebuild version=\"1.20\" xmlns=\"http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd\">\n" +
                "  <Solution name=\"Default\" path=\".\" frameworkVersion=\"net8_0\">\n" +
                "    <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                "    <Project name=\"MyApp\" path=\".\" type=\"Library\">\n" +
                "      <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                "      <Files>\n" +
                "        <Match path=\"Src\" pattern=\"*.cs\" buildAction=\"Compile\" os=\"linux\" />\n" +
                "      </Files>\n" +
                "    </Project>\n" +
                "  </Solution>\n" +
                "</Prebuild>");

            Assert.Throws<SchemaValidationException>(() => new Parser().Parse(file));
        }

        // --- Match/<Link> ----------------------------------------------------------------

        [Fact]
        public void TestMatchLinkChildBecomesLinkMetadata()
        {
            var doc = WriteDoc121(
                "      <Files>\n" +
                "        <Match path=\"Src\" pattern=\"*.cs\" buildAction=\"Compile\">\n" +
                "          <Link>virtual/renamed.cs</Link>\n" +
                "        </Match>\n" +
                "      </Files>\n");

            var csproj = GenerateCsproj(doc);
            Assert.Contains("virtual/renamed.cs", csproj);
        }

        // --- Assets ----------------------------------------------------------------------------

        [Fact]
        public void TestAssetsEmitContentItemsWithDestinationLink()
        {
            var doc = WriteDoc121(
                "      <Assets>\n" +
                "        <Include source=\"data/sample.json\" destination=\"assets/sample.json\" />\n" +
                "      </Assets>\n");

            var csproj = GenerateCsproj(doc);
            Assert.Contains("data/sample.json", csproj);
            Assert.Contains("assets/sample.json", csproj);
            Assert.Contains("PreserveNewest", csproj);
        }

        // --- Modeled legacy options -----------------------------------------------------------

        [Fact]
        public void TestModeledOptionsEmitSdkStyleProperties()
        {
            var doc = WriteDoc121(
                "",
                projectConfig:
                "<Configuration name=\"Debug\" platform=\"Any CPU\">\n" +
                "        <Options>\n" +
                "          <PreBuildEvent>echo pre</PreBuildEvent>\n" +
                "          <PostBuildEvent>echo post</PostBuildEvent>\n" +
                "          <GenerateDocumentation>true</GenerateDocumentation>\n" +
                "          <XmlDocFile>bin/MyApp.xml</XmlDocFile>\n" +
                "          <KeyFile>mykey.snk</KeyFile>\n" +
                "        </Options>\n" +
                "      </Configuration>");

            var csproj = GenerateCsproj(doc);
            Assert.Contains("<PreBuildEvent>echo pre</PreBuildEvent>", csproj);
            Assert.Contains("<PostBuildEvent>echo post</PostBuildEvent>", csproj);
            Assert.Contains("<GenerateDocumentationFile>true</GenerateDocumentationFile>", csproj);
            Assert.Contains("<DocumentationFile>bin/MyApp.xml</DocumentationFile>", csproj);
            Assert.Contains("<SignAssembly>true</SignAssembly>", csproj);
            Assert.Contains("<AssemblyOriginatorKeyFile>mykey.snk</AssemblyOriginatorKeyFile>", csproj);
        }

        // --- migration path ----------------------------------------------------------------------------

        [Fact]
        public void TestMigrateFrom120To121ProducesValidDocument()
        {
            var text120 =
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<Prebuild version=\"1.20\" xmlns=\"http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd\">\n" +
                "  <Solution name=\"Default\" path=\".\" frameworkVersion=\"net8_0\">\n" +
                "    <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                "    <Project name=\"MyApp\" path=\".\" type=\"Library\">\n" +
                "      <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                "      <Files>\n" +
                "        <Match path=\"Src\" pattern=\"*.cs\" buildAction=\"Compile\" os=\"linux\" />\n" +
                "      </Files>\n" +
                "    </Project>\n" +
                "  </Solution>\n" +
                "</Prebuild>";

            // A 1.20 document using 1.21 vocabulary is invalid until migrated...
            var file120 = Path.Combine(_sandbox, "from120.xml");
            File.WriteAllText(file120, text120);
            Assert.Throws<SchemaValidationException>(() => new Parser().Parse(file120));

            // ...and valid after migration to 1.21.
            var migrated = SchemaContract.MigrateVersion(text120, "1.21");
            var file121 = Path.Combine(_sandbox, "to121.xml");
            File.WriteAllText(file121, migrated);

            var def = new Parser().Parse(file121);
            Assert.NotNull(def);
        }
    }
}