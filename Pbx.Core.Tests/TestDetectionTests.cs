using System;
using System.IO;
using System.Linq;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// TASK-014 / audit H5: test-project detection must key off document data
    /// (Project@type="Test", schema-enumerated), not project-name substrings.
    /// </summary>
    public class TestDetectionTests
    {
        private const string FixturePackage = "FixturePkg.TestOnly";

        private static string BuildDocument(string docType, string projectName)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<Prebuild version=\"1.20\" xmlns=\"http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd\">\n" +
                "  <DefaultTestFixtures>\n" +
                "    <PackageReference Include=\"" + FixturePackage + "\" Version=\"1.2.3\" />\n" +
                "  </DefaultTestFixtures>\n" +
                "  <Solution name=\"Default\" path=\".\" frameworkVersion=\"net8_0\">\n" +
                "    <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                "    <Configuration name=\"Release\" platform=\"Any CPU\" />\n" +
                "    <Project name=\"" + projectName + "\" path=\".\" type=\"" + docType + "\">\n" +
                "      <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                "      <Configuration name=\"Release\" platform=\"Any CPU\" />\n" +
                "    </Project>\n" +
                "  </Solution>\n" +
                "</Prebuild>";
        }

        private static string GenerateCsproj(string docType, string projectName)
        {
            string xml = BuildDocument(docType, projectName);
            string tempFile = Path.Combine(Path.GetTempPath(), "pbx-tdet-" + Guid.NewGuid() + ".xml");
            File.WriteAllText(tempFile, xml);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-tdet-gen-" + Guid.NewGuid());
            Directory.CreateDirectory(rootDir);
            try
            {
                var parser = new Parser();
                var definition = parser.Parse(tempFile);
                var generator = new Generator(rootDir);
                generator.Generate(definition);
                string csprojPath = Directory.GetFiles(rootDir, projectName + ".csproj", SearchOption.AllDirectories).Single();
                return File.ReadAllText(csprojPath);
            }
            finally
            {
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
                File.Delete(tempFile);
            }
        }

        [Fact]
        public void TestNameSubstringNoLongerTriggersFixtureInjection()
        {
            // "Greatest" contains the substring "test" (Grea-TEST); under the old
            // name heuristic it received fixture injection. Detection is type-based now.
            string csproj = GenerateCsproj("Library", "Greatest");
            Assert.DoesNotContain(FixturePackage, csproj);
        }

        [Fact]
        public void TestTypeTestProjectReceivesFixtureInjection()
        {
            // Type="Test" is the document-data signal; the project name deliberately
            // contains no "test" substring, proving detection does not depend on it.
            string csproj = GenerateCsproj("Test", "Wat");
            Assert.Contains(FixturePackage, csproj);
            Assert.Contains("1.2.3", csproj);
        }

        private static string CompileRemoveValue(string csproj)
        {
            var m = System.Text.RegularExpressions.Regex.Match(csproj, "<Compile Remove=\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : string.Empty;
        }

        [Fact]
        public void TestTypeTestProjectSuppressesTestsCompileMask()
        {
            // TASK-2: a type="Test" project is meant to compile its own tree (the
            // OpenSim "duplicate assembly with tests added in" pattern). The Tests/**
            // baseline masks are a Library-project safeguard and must not strip the
            // Tests/ subdirs a test project owns; Library projects keep them.
            string testRemove = CompileRemoveValue(GenerateCsproj("Test", "Wat"));
            string libRemove = CompileRemoveValue(GenerateCsproj("Library", "Greatest"));

            Assert.DoesNotContain("Tests/**", testRemove);
            Assert.DoesNotContain("**/Tests/**", testRemove);
            // bin/obj hygiene masks still apply to test projects.
            Assert.Contains("obj/**", testRemove);
            // Library projects keep the Tests masks.
            Assert.Contains("Tests/**", libRemove);
            Assert.Contains("**/Tests/**", libRemove);
        }

        [Fact]
        public void TestTypeTestProjectExcludesAssemblyInfoFromCompile()
        {
            // TASK-2 (CS0579): whole-tree compilation of a type="Test" project sweeps in
            // every AssemblyInfo.cs beneath its path; each declares the same assembly-level
            // attributes, producing CS0579 "duplicate attribute" errors. Test assemblies are
            // not add-ins (never LoadPlugin-discovered), so the generator masks
            // **/AssemblyInfo.cs for test projects only. Library projects keep them compiled
            // (TASK-029: they carry [assembly: AddinRoot(...)] registrations).
            string testRemove = CompileRemoveValue(GenerateCsproj("Test", "Wat"));
            string libRemove = CompileRemoveValue(GenerateCsproj("Library", "Greatest"));

            Assert.Contains("**/AssemblyInfo.cs", testRemove);
            Assert.DoesNotContain("AssemblyInfo.cs", libRemove);
        }

        [Fact]
        public void TestTypeTestProjectBypassesEmptyReferenceGuard()
        {
            // The document declares no References/PackageReferences for the project.
            // A type="Test" project still gets its fixture (guard bypass); the
            // Library-named sibling proves the guard still early-returns otherwise.
            string testCsproj = GenerateCsproj("Test", "Wat");
            string libCsproj = GenerateCsproj("Library", "Greatest");
            Assert.Contains(FixturePackage, testCsproj);
            Assert.DoesNotContain(FixturePackage, libCsproj);
        }
    }
}
