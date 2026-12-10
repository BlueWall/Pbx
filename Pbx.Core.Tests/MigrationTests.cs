using System;
using System.IO;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// SchemaContract.MigrateVersion: the document-rewrite engine behind
    /// `pbx /migrate`. Text-level, format-preserving, idempotent; moves both
    /// the root version attribute and every prebuild-{version}.xsd namespace URI.
    /// </summary>
    public class MigrationTests
    {
        private const string Doc120 =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<Prebuild version=\"1.20\" xmlns=\"http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd\">\n" +
            "  <Solution name=\"S\">\n" +
            "    <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
            "  </Solution>\n" +
            "</Prebuild>";

        [Fact]
        public void TestMigrateUpgradesVersionAttributeAndNamespaceUri()
        {
            var migrated = SchemaContract.MigrateVersion(Doc120, "9.99");

            Assert.Contains("version=\"9.99\"", migrated);
            Assert.Contains("prebuild-9.99.xsd", migrated);
            Assert.DoesNotContain("1.20", migrated);
        }

        [Fact]
        public void TestMigrateDefaultsToCurrentContractVersion()
        {
            var migrated = SchemaContract.MigrateVersion(Doc120, null);

            Assert.Contains($"version=\"{SchemaContract.Version}\"", migrated);
            Assert.Contains($"prebuild-{SchemaContract.Version}.xsd", migrated);
        }

        [Fact]
        public void TestMigrateIsIdempotent()
        {
            var once = SchemaContract.MigrateVersion(Doc120, "9.99");
            var twice = SchemaContract.MigrateVersion(once, "9.99");

            Assert.Equal(once, twice);
        }

        [Fact]
        public void TestMigratePreservesSurroundingFormatting()
        {
            // Only the version attribute and the schema URI should change; every
            // other byte (indentation, element order, xml declaration) survives.
            var migrated = SchemaContract.MigrateVersion(Doc120, "9.99");
            var expected = Doc120
                .Replace("version=\"1.20\"", "version=\"9.99\"")
                .Replace("prebuild-1.20.xsd", "prebuild-9.99.xsd");

            Assert.Equal(expected, migrated);
        }

        [Fact]
        public void TestMigrateThrowsWhenRootHasNoVersionAttribute()
        {
            var doc = "<Prebuild><Solution name=\"S\"><Configuration name=\"D\" platform=\"P\"/></Solution></Prebuild>";

            var ex = Assert.Throws<InvalidOperationException>(() => SchemaContract.MigrateVersion(doc, "9.99"));
            Assert.Contains("no version attribute", ex.Message);
        }

        [Fact]
        public void TestMigrateThrowsOnNonPrebuildDocument()
        {
            var ex = Assert.Throws<InvalidOperationException>(() => SchemaContract.MigrateVersion("<Project/>", "9.99"));
            Assert.Contains("No <Prebuild> root element", ex.Message);
        }

        [Fact]
        public void TestReadEmbeddedSchemaReturnsCurrentSchema()
        {
            var schema = Parser.ReadEmbeddedSchema(SchemaContract.Version);

            Assert.Contains("prebuild-" + SchemaContract.Version + ".xsd", schema);
            Assert.Contains("<xs:schema", schema);
        }

        [Fact]
        public void TestReadEmbeddedSchemaListsAvailableVersionsOnMiss()
        {
            var ex = Assert.Throws<FileNotFoundException>(() => Parser.ReadEmbeddedSchema("7.77"));

            Assert.Contains("7.77", ex.Message);
            foreach (var v in Parser.AvailableSchemaVersions)
                Assert.Contains(v, ex.Message);
        }
    }
}