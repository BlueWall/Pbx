using System;
using System.IO;
using System.Linq;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// XSD version compliance, driven by a real reverse-engineered oracle
    /// document: the 1.20 contract version/namespace, the minimum-supported
    /// version floor, and strict version matching (decision-001).
    /// </summary>
    [Collection("ConsoleIO")]
    public class XsdVersionComplianceTests : IDisposable
    {
        private readonly string _sandbox;
        private readonly string _doc;

        public XsdVersionComplianceTests()
        {
            _sandbox = OracleTestbed.CreateSandbox();
            _doc = Path.Combine(_sandbox, "prebuild.xml");
            File.WriteAllText(_doc, SchemaContract.CreateTemplateXml());
            var generator = new Generator(_sandbox);
            generator.SyncSolution(Path.Combine(_sandbox, "Oracle.sln"), _doc);
        }

        public void Dispose()
        {
            try { Directory.Delete(_sandbox, true); } catch (IOException) { }
        }

        /// <summary>
        /// Takes the reverse-engineered oracle document and rewrites its Prebuild
        /// version attribute, returning the mutated text.
        /// </summary>
        private string MutateVersion(string newVersion)
        {
            var text = File.ReadAllText(_doc);
            var mutated = text.Replace($"<Prebuild version=\"{SchemaContract.Version}\"",
                                       $"<Prebuild version=\"{newVersion}\"");
            Assert.NotEqual(text, mutated); // the mutation must actually apply
            return mutated;
        }

        private string WriteMutated(string mutatedText)
        {
            var file = Path.Combine(_sandbox, "mutated.xml");
            File.WriteAllText(file, mutatedText);
            return file;
        }

        // --- contract identity ---------------------------------------------------

        [Fact]
        public void TestOracleDocumentDeclaresContractVersionAndNamespace()
        {
            var text = File.ReadAllText(_doc);
            Assert.Contains($"version=\"{SchemaContract.Version}\"", text);
            Assert.Contains($"xmlns=\"{SchemaContract.TargetNamespace}\"", text);

            // The contract document parses cleanly: version accepted, content valid.
            var def = new Parser().Parse(_doc);
            Assert.NotNull(def);
        }

        [Fact]
        public void TestEmbeddedSchemaInventoryIsExactly120And121()
        {
            // Release vocabulary: 1.20 (sprint freeze floor) and 1.21 (TASK-026
            // additions: Match@os, Match/<Link>, Project/Assets, Include element).
            Assert.Equal(new[] { "1.20", "1.21" }, Parser.AvailableSchemaVersions);
        }

        [Fact]
        public void TestContractTemplateIsValidatesAgainstEmbeddedSchema()
        {
            var file = Path.Combine(_sandbox, "template.xml");
            File.WriteAllText(file, SchemaContract.CreateTemplateXml());

            var def = new Parser().Parse(file);
            Assert.NotNull(def);
        }

        // --- minimum supported version floor -----------------------------------------

        [Theory]
        [InlineData("1.0")]
        [InlineData("1.9")]   // numeric, not lexicographic: 1.9 < 1.20
        [InlineData("1.19")]
        public void TestVersionBelowFloorIsRejectedWithMigrationGuidance(string version)
        {
            var file = WriteMutated(MutateVersion(version));

            var ex = Assert.Throws<FileNotFoundException>(() => new Parser().Parse(file));
            Assert.Contains("below the minimum supported version", ex.Message);
            Assert.Contains(SchemaContract.MinSupportedVersion, ex.Message);
        }

        // --- strict matching above the floor (decision-001) -----------------------------

        [Theory]
        [InlineData("2.0")]
        [InlineData("9.99")]
        public void TestVersionAboveFloorWithoutMatchingSchemaIsRejected(string version)
        {
            var file = WriteMutated(MutateVersion(version));

            var ex = Assert.Throws<FileNotFoundException>(() => new Parser().Parse(file));
            Assert.Contains("was not found", ex.Message);
            // The failure message must be self-documenting about what IS embedded.
            foreach (var v in Parser.AvailableSchemaVersions)
            {
                Assert.Contains(v, ex.Message);
            }
        }

        [Fact]
        public void TestVersionAtFloorIsAccepted()
        {
            // Control: exactly the floor parses (the constructor document is 1.20).
            var def = new Parser().Parse(_doc);
            Assert.NotNull(def);
        }

        [Fact]
        public void TestVersion121IsAcceptedAgainstEmbeddedSchema()
        {
            // 1.21 is an embedded schema version (TASK-026): documents declaring it
            // validate against the 1.21 schema, including its new vocabulary.
            var text = File.ReadAllText(_doc)
                .Replace("version=\"1.20\"", "version=\"1.21\"")
                .Replace("prebuild-1.20.xsd", "prebuild-1.21.xsd");
            var file = Path.Combine(_sandbox, "v121.xml");
            File.WriteAllText(file, text);

            var def = new Parser().Parse(file);
            Assert.NotNull(def);
        }

        // --- validation-skip characterization -----------------------------------------

        [Fact]
        public void TestDocumentWithoutVersionAttributeSkipsSchemaValidation()
        {
            // Characterization: the version attribute is the validation trigger.
            // Removing it disables both the floor check and content validation.
            var text = File.ReadAllText(_doc);
            var noVersion = text.Replace($" version=\"{SchemaContract.Version}\"", "");
            var file = Path.Combine(_sandbox, "no-version.xml");
            File.WriteAllText(file, noVersion);

            var def = new Parser().Parse(file);
            Assert.NotNull(def);
        }

        [Fact]
        public void TestForeignNamespaceWithContractVersionIsNotEnforced()
        {
            // Characterization: only the version attribute drives schema selection;
            // the xmlns URI itself is not enforced by the parser, so a document in
            // an unrelated namespace still parses when it declares version 1.20.
            var text = File.ReadAllText(_doc);
            var foreign = text.Replace(SchemaContract.TargetNamespace, "urn:pbx-compliance-probe");
            var file = Path.Combine(_sandbox, "foreign-ns.xml");
            File.WriteAllText(file, foreign);

            var def = new Parser().Parse(file);
            Assert.NotNull(def);
        }

        [Fact]
        public void TestBelowFloorFragmentIsRejectedEvenAsAnInclude()
        {
            // The floor applies to any Prebuild-root document, including one that
            // arrives via modular inclusion: a versioned fragment cannot smuggle
            // an out-of-contract document past validation.
            var fragment = Path.Combine(_sandbox, "bad-fragment.xml");
            File.WriteAllText(fragment,
                "<Prebuild version=\"1.0\">\n" +
                "  <Solution name=\"Bad\">\n" +
                "    <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                "  </Solution>\n" +
                "</Prebuild>");

            var ex = Assert.Throws<FileNotFoundException>(() => new Parser().Parse(fragment));
            Assert.Contains("below the minimum supported version", ex.Message);
        }
    }
}