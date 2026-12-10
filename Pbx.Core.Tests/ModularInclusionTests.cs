using System;
using System.IO;
using System.Linq;
using Pbx.Core;
using Pbx.Core.Model;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// Modular inclusion semantics, exercised against the pbx-oracle testbed:
    /// processing-instruction includes (exact path and glob), the &lt;Include&gt;
    /// element form, transitive nesting, and the circular/missing-include guards.
    ///
    /// Document vocabulary under test (mirrors the live opensim.pbx pattern):
    ///   * master document declares version="1.20" + the contract namespace and
    ///     embeds  <?include file="..."/>  processing instructions inside its
    ///     &lt;Solution&gt; block;
    ///   * fragments are bare &lt;Project&gt; roots merged into the including
    ///     solution (the addon-modules contract).
    /// </summary>
    [Collection("ConsoleIO")]
    public class ModularInclusionTests : IDisposable
    {
        private readonly string _sandbox;

        public ModularInclusionTests()
        {
            _sandbox = OracleTestbed.CreateSandbox();
        }

        public void Dispose()
        {
            try { Directory.Delete(_sandbox, true); } catch (IOException) { }
        }

        // --- fixture helpers -------------------------------------------------

        private static string ProjectFragment(string name, string path, string type) =>
            $"<Project name=\"{name}\" path=\"{path}\" type=\"{type}\">" +
            "<Configuration name=\"Debug\" platform=\"Any CPU\" />" +
            "</Project>";

        private string WriteFile(string relativePath, string content)
        {
            var full = Path.Combine(_sandbox, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
            return full;
        }

        /// <summary>
        /// Master document in the live opensim.pbx shape: versioned Prebuild root
        /// with one Solution whose body carries an include directive. Passing an
        /// empty version attribute omits it entirely (skips schema validation).
        /// </summary>
        private string WriteMasterDoc(string includeDirective, string versionAttr = "1.20", string? xmlns = null)
        {
            var rootAttrs = string.IsNullOrEmpty(versionAttr)
                ? ""
                : $" version=\"{versionAttr}\" xmlns=\"{xmlns ?? SchemaContract.TargetNamespace}\"";
            return WriteFile("prebuild.xml",
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                $"<Prebuild{rootAttrs}>\n" +
                "  <Solution name=\"Oracle\" path=\"./\">\n" +
                "    <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                $"    {includeDirective}\n" +
                "  </Solution>\n" +
                "</Prebuild>");
        }

        private static PrebuildDefinition Parse(string path) => new Parser().Parse(path);

        private static ProjectDefinition? FindProject(PrebuildDefinition def, string name) =>
            def.Solutions.SelectMany(s => s.Projects)
                         .FirstOrDefault(p => p.Name == name);

        private void WriteOracleModuleFragments()
        {
            WriteFile("modules/Oracle.Core/prebuild.xml",
                ProjectFragment("Oracle.Core", "Oracle.Core", "Library"));
            WriteFile("modules/Oracle.Cli/prebuild.xml",
                ProjectFragment("Oracle.Cli", "Oracle.Cli", "Exe"));
            WriteFile("modules/Oracle.Tests/prebuild.xml",
                ProjectFragment("Oracle.Tests", "Oracle.Tests", "Test"));
        }

        // --- processing-instruction includes -----------------------------------

        [Fact]
        public void TestProcessingInstructionIncludeMergesFragmentProjects()
        {
            WriteOracleModuleFragments();
            var master = WriteMasterDoc("<?include file=\"modules/Oracle.Core/prebuild.xml\"?>");

            var def = Parse(master);

            // The fragment project merges into the master's solution (not a
            // separate "Default" solution) because the PI sits inside <Solution>.
            var sol = Assert.Single(def.Solutions);
            Assert.Equal("Oracle", sol.Name);
            var proj = Assert.Single(sol.Projects);
            Assert.Equal("Oracle.Core", proj.Name);
            Assert.Equal("Library", proj.Type);
        }

        [Fact]
        public void TestGlobStarIncludeCollectsAllModuleFragments()
        {
            WriteOracleModuleFragments();
            var master = WriteMasterDoc("<?include file=\"modules/*/prebuild.xml\"?>");

            var def = Parse(master);

            var sol = Assert.Single(def.Solutions);
            var names = sol.Projects.Select(p => p.Name).OrderBy(n => n).ToArray();
            Assert.Equal(new[] { "Oracle.Cli", "Oracle.Core", "Oracle.Tests" }, names);
        }

        [Fact]
        public void TestQuestionMarkWildcardIncludeSelectsSingleLevelMatches()
        {
            WriteOracleModuleFragments();
            // "???" matches exactly one character per position: Oracle.Cli only
            // (Core has four characters after the dot, Tests has five).
            var master = WriteMasterDoc("<?include file=\"modules/Oracle.???/prebuild.xml\"?>");

            var def = Parse(master);

            var sol = Assert.Single(def.Solutions);
            var proj = Assert.Single(sol.Projects);
            Assert.Equal("Oracle.Cli", proj.Name);
        }

        // --- <Include> element form --------------------------------------------

        [Fact]
        public void TestIncludeElementFormMergesProjects()
        {
            WriteOracleModuleFragments();
            // No version attribute => schema validation is skipped, so the
            // schema-undeclared <Include> element parses fine.
            var master = WriteMasterDoc("<Include file=\"modules/Oracle.Cli/prebuild.xml\" />",
                versionAttr: "");

            var def = Parse(master);

            var sol = Assert.Single(def.Solutions);
            var proj = Assert.Single(sol.Projects);
            Assert.Equal("Oracle.Cli", proj.Name);
        }

        [Fact]
        public void TestIncludeElementFormIsNotSchemaValidWhenVersionDeclared()
        {
            WriteOracleModuleFragments();
            // Characterization: the 1.20 XSD does not declare an <Include> element,
            // so the element form is rejected on 1.20 documents. Schema 1.21 promotes
            // <Include> to first-class vocabulary (TASK-026) — see the 1.21 companion
            // test below. The live opensim.pbx uses the PI form, which remains
            // schema-invisible at every version.
            var master = WriteMasterDoc("<Include file=\"modules/Oracle.Cli/prebuild.xml\" />",
                xmlns: "http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd");

            Assert.Throws<SchemaValidationException>(() => Parse(master));
        }

        [Fact]
        public void TestIncludeElementFormIsValidOnVersion121Document()
        {
            // Schema 1.21 / TASK-026: the <Include> element is now declared, so the
            // element form validates on a version="1.21" document and merges fragments.
            WriteOracleModuleFragments();
            var master = WriteMasterDoc("<Include file=\"modules/Oracle.Cli/prebuild.xml\" />",
                versionAttr: "1.21", xmlns: "http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd");

            var def = Parse(master);
            Assert.NotNull(FindProject(def, "Oracle.Cli"));
        }

        // --- nesting and guards ------------------------------------------------

        [Fact]
        public void TestNestedIncludeResolvesTransitively()
        {
            // Fragment A (Prebuild root) includes fragment B (bare Project root)
            // via a PI whose path is relative to A's own directory.
            WriteFile("modules/nested/a.xml",
                "<Prebuild>\n" +
                "  <Solution name=\"NA\">\n" +
                "    <?include file=\"b.xml\"?>\n" +
                "  </Solution>\n" +
                "</Prebuild>");
            WriteFile("modules/nested/b.xml",
                ProjectFragment("Oracle.Core", "Oracle.Core", "Library"));
            var master = WriteMasterDoc("<?include file=\"modules/nested/a.xml\"?>");

            var def = Parse(master);

            // b.xml's project must be present exactly once; resolution of the PI
            // inside a.xml is relative to a.xml's directory, not the master's.
            var all = def.Solutions.SelectMany(s => s.Projects).ToArray();
            var match = all.Where(p => p.Name == "Oracle.Core").ToArray();
            Assert.Single(match);
        }

        [Fact]
        public void TestCircularIncludeIsDetectedAndSkipped()
        {
            // a.xml includes b.xml; b.xml includes a.xml back. The visited-file
            // guard must break the cycle with a warning, never a hang or duplicate.
            WriteFile("modules/circ/a.xml",
                "<Prebuild>\n" +
                "  <Solution name=\"CA\">\n" +
                "    <?include file=\"b.xml\"?>\n" +
                "  </Solution>\n" +
                "</Prebuild>");
            // b.xml includes a.xml back and carries a real project so the skip is observable.
            WriteFile("modules/circ/b.xml",
                "<Prebuild>\n" +
                "  <Solution name=\"CB\">\n" +
                "    <?include file=\"a.xml\"?>\n" +
                "    " + ProjectFragment("Oracle.Core", "Oracle.Core", "Library") + "\n" +
                "  </Solution>\n" +
                "</Prebuild>");
            var master = WriteMasterDoc("<?include file=\"modules/circ/a.xml\"?>");

            string captured = null!;
            PrebuildDefinition def = null!;
            captured = OracleTestbed.CaptureConsole(() => def = Parse(master));

            Assert.Contains("Circular inclusion detected", captured);
            // Exactly one instance of the project survives; the cycle is broken.
            var all = def.Solutions.SelectMany(s => s.Projects).ToArray();
            Assert.Single(all.Where(p => p.Name == "Oracle.Core"));
        }

        [Fact]
        public void TestMissingIncludeWarnsAndParsesRemainder()
        {
            WriteOracleModuleFragments();
            var master = WriteMasterDoc(
                "<?include file=\"modules/does-not-exist/prebuild.xml\"?>");

            string captured = null!;
            PrebuildDefinition def = null!;
            captured = OracleTestbed.CaptureConsole(() => def = Parse(master));

            Assert.Contains("Included file not found", captured);
            // The missing include is skipped; the rest of the document parses.
            var sol = Assert.Single(def.Solutions);
            Assert.Equal("Oracle", sol.Name);
        }

        [Fact]
        public void TestBareProjectFragmentDocumentYieldsDefaultSolution()
        {
            // Parsing a fragment file directly (the addon-modules contract) wraps
            // it in a synthesized "Default" solution.
            var fragment = WriteFile("modules/Oracle.Cli/prebuild.xml",
                ProjectFragment("Oracle.Cli", "Oracle.Cli", "Exe"));

            var def = Parse(fragment);

            var sol = Assert.Single(def.Solutions);
            Assert.Equal("Default", sol.Name);
            var proj = Assert.Single(sol.Projects);
            Assert.Equal("Oracle.Cli", proj.Name);
            Assert.Equal("Exe", proj.Type);
        }

        // --- forward generation from a modular document -----------------------------

        [Fact]
        public void TestModularDocumentForwardGeneratesAllProjects()
        {
            WriteOracleModuleFragments();
            var master = WriteMasterDoc("<?include file=\"modules/*/prebuild.xml\"?>");

            var def = Parse(master);
            new Generator(_sandbox).Generate(def);

            // Fragment-declared project paths resolve against the master document's
            // directory (rootDir), so generated csproj files land beside the real
            // oracle projects inside the sandbox.
            foreach (var name in new[] { "Oracle.Core", "Oracle.Cli", "Oracle.Tests" })
            {
                var generated = OracleTestbed.ProjectCsproj(_sandbox, name);
                Assert.True(File.Exists(generated), $"missing generated project: {name}");
            }

            // Type vocabulary survives into generated MSBuild output.
            var cliCsproj = File.ReadAllText(OracleTestbed.ProjectCsproj(_sandbox, "Oracle.Cli"));
            Assert.Contains("<OutputType>Exe</OutputType>", cliCsproj);

            // The solution file is regenerated with the solution's name.
            Assert.True(File.Exists(Path.Combine(_sandbox, "Oracle.sln")));
        }
    }
}