using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Pbx.Core;
using Pbx.Core.Model;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// Reverse engineering (SyncToXml / SyncSolution) driven by the real
    /// pbx-oracle ground-truth projects, plus the full reverse→forward round
    /// trip: handwritten csproj/sln → prebuild.xml → generated csproj/sln.
    /// </summary>
    [Collection("ConsoleIO")]
    public class ReverseEngineeringOracleTests : IDisposable
    {
        private readonly string _sandbox;
        private readonly string _doc;

        public ReverseEngineeringOracleTests()
        {
            _sandbox = OracleTestbed.CreateSandbox();
            _doc = Path.Combine(_sandbox, "prebuild.xml");
            // Bootstrap the reverse target with the contract template: version,
            // namespace, and an empty <Solution name="Default"> block.
            File.WriteAllText(_doc, SchemaContract.CreateTemplateXml());
        }

        public void Dispose()
        {
            try { Directory.Delete(_sandbox, true); } catch (IOException) { }
        }

        private Generator NewGenerator() => new Generator(_sandbox);

        private string Csproj(string projectName) => OracleTestbed.ProjectCsproj(_sandbox, projectName);

        private static ProjectDefinition FindProject(PrebuildDefinition def, string name) =>
            def.Solutions.SelectMany(s => s.Projects).First(p => p.Name == name);

        // --- lightweight csproj comparison helpers (no MSBuild dependency) ----------

        private static XDocument OpenCsproj(string path) => XDocument.Load(path);

        private static string? Property(XDocument doc, string name) =>
            doc.Root!.Elements().Elements(name).FirstOrDefault()?.Value;

        private static IEnumerable<string> CompileRemoves(XDocument doc) =>
            doc.Root!.Descendants("Compile")
                .Where(e => e.Attribute("Remove") != null)
                .Select(e => e.Attribute("Remove")!.Value.Replace('\\', '/'))
                .OrderBy(s => s, StringComparer.Ordinal);

        private static IEnumerable<string> ContentCopySemantics(XDocument doc) =>
            doc.Root!.Descendants()
                .Where(e => e.Name == "None" || e.Name == "Content")
                .Select(e =>
                {
                    var path = (string?)e.Attribute("Update") ?? (string?)e.Attribute("Include") ?? "";
                    // MSBuild accepts copy metadata either as an attribute or as a
                    // child element; handwritten fixtures use the attribute form,
                    // the generator emits the child-element form.
                    var copy = (string?)e.Attribute("CopyToOutputDirectory")
                               ?? e.Elements("CopyToOutputDirectory").FirstOrDefault()?.Value
                               ?? "";
                    return $"{path.Replace('\\', '/')}|{copy}";
                })
                .OrderBy(s => s, StringComparer.Ordinal);

        private static IEnumerable<string> PackageRefs(XDocument doc) =>
            doc.Root!.Descendants("PackageReference")
                .Select(e =>
                {
                    // Version metadata may appear as an attribute (handwritten form)
                    // or as a child element (generator's AddMetadata form).
                    var version = (string?)e.Attribute("Version")
                                  ?? e.Elements("Version").FirstOrDefault()?.Value;
                    return $"{(string?)e.Attribute("Include")}@{version}";
                })
                .OrderBy(s => s, StringComparer.Ordinal);

        // --- type detection ----------------------------------------------------

        [Fact]
        public void TestSyncToXmlOracleCoreMapsLibrary()
        {
            NewGenerator().SyncToXml(Csproj("Oracle.Core"), _doc);

            var def = new Parser().Parse(_doc);
            var proj = FindProject(def, "Oracle.Core");
            Assert.Equal("Library", proj.Type);
        }

        [Fact]
        public void TestSyncToXmlOracleCliMapsExeWithProjectReference()
        {
            NewGenerator().SyncToXml(Csproj("Oracle.Cli"), _doc);

            var def = new Parser().Parse(_doc);
            var proj = FindProject(def, "Oracle.Cli");
            Assert.Equal("Exe", proj.Type);
            // ProjectReference ..\Oracle.Core\Oracle.Core.csproj reverse-engineers
            // to a plain <Reference name="Oracle.Core"/> in the document.
            var reference = Assert.Single(proj.References);
            Assert.Equal("Oracle.Core", reference.Name);
        }

        [Fact]
        public void TestSyncToXmlOracleTestsMapsTestTypeAndPackageReferences()
        {
            NewGenerator().SyncToXml(Csproj("Oracle.Tests"), _doc);

            var def = new Parser().Parse(_doc);
            var proj = FindProject(def, "Oracle.Tests");
            // IsTestProject=true + Microsoft.NET.Test.Sdk both classify as Test.
            Assert.Equal("Test", proj.Type);

            var packages = proj.PackageReferences.ToDictionary(p => p.Name, p => p.Version);
            Assert.Equal("2.4.2", packages["xunit"]);
            Assert.Equal("17.6.0", packages["Microsoft.NET.Test.Sdk"]);
            Assert.Equal("2.4.5", packages["xunit.runner.visualstudio"]);
            Assert.Equal("6.0.0", packages["coverlet.collector"]);
            // The Test project's ProjectReference on Oracle.Core is captured too.
            Assert.Contains(proj.References, r => r.Name == "Oracle.Core");
        }

        // --- exclusion and copy semantics ------------------------------------------

        [Fact]
        public void TestSyncToXmlCapturesCompileExclusionsAndCopySemantics()
        {
            NewGenerator().SyncToXml(Csproj("Oracle.Core"), _doc);

            var def = new Parser().Parse(_doc);
            var proj = FindProject(def, "Oracle.Core");

            // <Compile Remove="excluded/**" /> becomes an excluding Match.
            var compileMatch = proj.Files.FirstOrDefault(f =>
                f.BuildAction == "Compile" &&
                f.Excludes.Any(e => e.Pattern == "excluded/**"));
            Assert.NotNull(compileMatch);

            // <None Update="data/sample.json" CopyToOutputDirectory="PreserveNewest" />
            // becomes a copyToOutput Match.
            var copyMatch = proj.Files.FirstOrDefault(f =>
                f.BuildAction == "None" &&
                f.CopyToOutput == "PreserveNewest" &&
                f.Pattern == "sample.json");
            Assert.NotNull(copyMatch);
        }

        // --- solution identity ------------------------------------------------------

        [Fact]
        public void TestSyncSolutionReflectsSolutionIdentity()
        {
            NewGenerator().SyncSolution(Path.Combine(_sandbox, "Oracle.sln"), _doc);

            var def = new Parser().Parse(_doc);
            var sol = Assert.Single(def.Solutions);
            Assert.Equal("Oracle", sol.Name);
            // All oracle projects target net8.0; the token is the exact inverse of
            // MapTargetFramework.
            Assert.Equal("net8_0", sol.FrameworkVersion);

            var names = sol.Projects.Select(p => p.Name).OrderBy(n => n).ToArray();
            Assert.Equal(new[] { "Oracle.Cli", "Oracle.Core", "Oracle.Tests" }, names);
        }

        [Fact]
        public void TestSyncToXmlIsIdempotent()
        {
            var generator = NewGenerator();
            generator.SyncToXml(Csproj("Oracle.Core"), _doc);
            generator.SyncToXml(Csproj("Oracle.Core"), _doc);

            var text = File.ReadAllText(_doc);
            // The regex-replace path updates the existing block in place: exactly
            // one <Project name="Oracle.Core" ...> survives.
            var count = System.Text.RegularExpressions.Regex.Matches(text,
                @"<Project\s+[^>]*name=""Oracle\.Core""").Count;
            Assert.Equal(1, count);

            var def = new Parser().Parse(_doc);
            Assert.Single(def.Solutions.SelectMany(s => s.Projects)
                .Where(p => p.Name == "Oracle.Core"));
        }

        // --- full reverse→forward round trip ------------------------------------------

        [Fact]
        public void TestReverseThenForwardOracleRoundTripPreservesSemantics()
        {
            // Snapshot the handwritten ground truth before forward generation
            // overwrites it in place.
            var handwritten = new[] { "Oracle.Core", "Oracle.Cli", "Oracle.Tests" }
                .ToDictionary(n => n, n => OpenCsproj(Csproj(n)));

            var generator = NewGenerator();
            generator.SyncSolution(Path.Combine(_sandbox, "Oracle.sln"), _doc);

            // The reverse-engineered document must itself be schema-valid: the
            // parse below runs content validation against the embedded 1.20 XSD.
            var def = new Parser().Parse(_doc);

            // Forward generation writes generated csproj/sln files into the sandbox.
            generator.Generate(def);

            foreach (var name in new[] { "Oracle.Core", "Oracle.Cli", "Oracle.Tests" })
            {
                Assert.True(File.Exists(Csproj(name)), $"missing regenerated project file: {name}");
            }
            var regeneratedSln = Path.Combine(_sandbox, "Oracle.sln");
            Assert.True(File.Exists(regeneratedSln));
            var slnText = File.ReadAllText(regeneratedSln);
            foreach (var name in new[] { "Oracle.Core", "Oracle.Cli", "Oracle.Tests" })
            {
                Assert.Contains(name, slnText);
            }

            // Semantic comparison, handwritten vs regenerated:
            foreach (var name in new[] { "Oracle.Core", "Oracle.Cli", "Oracle.Tests" })
            {
                var hand = handwritten[name];
                var regen = OpenCsproj(Csproj(name));

                // Target framework survives via the frameworkVersion token.
                Assert.Equal(Property(hand, "TargetFramework"), Property(regen, "TargetFramework"));

                // OutputType semantics: Cli must stay executable; the rest are
                // class libraries (MSBuild default == explicit Library).
                var handOutput = Property(hand, "OutputType");
                var regenOutput = Property(regen, "OutputType");
                if (name == "Oracle.Cli")
                {
                    Assert.Equal("Exe", handOutput);
                    Assert.Equal("Exe", regenOutput);
                }
                else
                {
                    Assert.True(string.IsNullOrEmpty(handOutput));
                    Assert.True(string.IsNullOrEmpty(regenOutput) || regenOutput == "Library");
                }
            }

            // Compile exclusions survive the round trip. The generator additionally
            // injects standard hygiene globs (Tests/bin/obj/AssemblyInfo) into every
            // project, so the handwritten set must be a SUBSET of the regenerated one.
            var coreHand = handwritten["Oracle.Core"];
            var coreRegen = OpenCsproj(Csproj("Oracle.Core"));
            var handCompileRemoves = CompileRemoves(coreHand)
                .SelectMany(v => v.Split(';', StringSplitOptions.RemoveEmptyEntries));
            var regenCompileRemoves = CompileRemoves(coreRegen)
                .SelectMany(v => v.Split(';', StringSplitOptions.RemoveEmptyEntries))
                .ToHashSet(StringComparer.Ordinal);
            Assert.NotEmpty(handCompileRemoves);
            foreach (var glob in handCompileRemoves)
            {
                Assert.True(regenCompileRemoves.Contains(glob),
                    $"round trip lost compile exclusion '{glob}'");
            }

            // Content copy semantics survive the round trip.
            Assert.Equal(ContentCopySemantics(coreHand), ContentCopySemantics(coreRegen));

            // The test project's package references survive the round trip.
            var testsHand = handwritten["Oracle.Tests"];
            var testsRegen = OpenCsproj(Csproj("Oracle.Tests"));
            Assert.Equal(PackageRefs(testsHand), PackageRefs(testsRegen));

            // The executable's project reference on the library survives.
            var cliRegen = OpenCsproj(Csproj("Oracle.Cli"));
            Assert.Contains(cliRegen.Root!.Descendants(), e =>
                (e.Name == "ProjectReference" || e.Name == "Reference") &&
                (((string?)e.Attribute("Include") ?? "").Contains("Oracle.Core") ||
                 ((string?)e.Attribute("Name") ?? "") == "Oracle.Core"));
        }
    }
}