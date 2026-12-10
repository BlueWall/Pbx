using System;
using System.IO;
using System.Linq;
using Microsoft.Build.Construction;
using Pbx.Core;
using Pbx.Core.Model;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// TASK-018 / publish workstream: publish profiles must shape generated output
    /// (SelfContained / RuntimeIdentifier / PublishSingleFile / PublishTrimmed),
    /// fail loudly on an unknown profile name (no silent fall-through), and apply
    /// post-publish output shaping (excludeGlobs, ConfigAnchor) per PublishDoc.md.
    /// </summary>
    [Collection("ConsoleIO")]
    public class PublishProfileTests
    {
        private const string DocTemplate = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.20"" xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd"">
  <PublishProfiles>
    <Profile name=""oracle"" outputDirectory=""publish/oracle"" trimBinaries=""true"" selfContained=""true"" runtimeIdentifier=""win-x64"" singleFile=""true"" configuration=""Release"">
      <IncludeProject name=""MyApp"" />
    </Profile>
  </PublishProfiles>
  <Solution name=""Default"" path=""."" frameworkVersion=""net8_0"">
    <Configuration name=""Debug"" platform=""Any CPU"" />
    <Configuration name=""Release"" platform=""Any CPU"" />
    <Project name=""MyApp"" path=""."" type=""Exe"">
      <Configuration name=""Debug"" platform=""Any CPU"" />
      <Configuration name=""Release"" platform=""Any CPU"" />
    </Project>
  </Solution>
</Prebuild>";

        /// <summary>
        /// Parses + generates through the named-profile path (profileName null = normal
        /// generation) and returns (generated MyApp.csproj text, captured console).
        /// </summary>
        private static (string csproj, string captured) Generate(string xml, string? profileName)
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "pbx-pubprof-test-" + Guid.NewGuid() + ".xml");
            File.WriteAllText(tempFile, xml);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-pubprof-gen-" + Guid.NewGuid());
            Directory.CreateDirectory(rootDir);
            var originalOut = Console.Out;
            var captured = new StringWriter();
            try
            {
                Console.SetOut(captured);
                var parser = new Parser();
                var definition = parser.Parse(tempFile);
                var generator = new Generator(rootDir);
                if (profileName == null) generator.Generate(definition);
                else generator.Generate(definition, profileName);
                string csprojPath = Path.Combine(rootDir, "MyApp.csproj");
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

        [Fact]
        public void TestProfileAttributesAreEmittedInGeneratedProject()
        {
            var (csproj, _) = Generate(DocTemplate, "oracle");

            Assert.Contains("<SelfContained>true</SelfContained>", csproj);
            Assert.Contains("<RuntimeIdentifier>win-x64</RuntimeIdentifier>", csproj);
            Assert.Contains("<PublishSingleFile>true</PublishSingleFile>", csproj);
            Assert.Contains("<PublishTrimmed>true</PublishTrimmed>", csproj);

            // The profile declares configuration="Release": the emitted group must be
            // conditioned so profile properties never leak into other configurations.
            var root = LoadGenerated(csproj);
            var group = root.PropertyGroups.FirstOrDefault(g =>
                g.Children.OfType<ProjectPropertyElement>().Any(p => p.Name == "SelfContained"));
            Assert.NotNull(group);
            Assert.Equal("'$(Configuration)' == 'Release'", group!.Condition);
        }

        /// <summary>Loads generated csproj text through the MSBuild Construction API.</summary>
        private static ProjectRootElement LoadGenerated(string csprojText)
        {
            string temp = Path.GetTempFileName();
            try
            {
                File.WriteAllText(temp, csprojText);
                return ProjectRootElement.Open(temp) ?? throw new InvalidOperationException("generated csproj did not load");
            }
            finally
            {
                try { File.Delete(temp); } catch { /* best effort */ }
            }
        }

        [Fact]
        public void TestProfileWithoutConfigurationAttribute_EmitsUnconditionalGroup()
        {
            string xml = DocTemplate.Replace(" configuration=\"Release\"", "");
            var (csproj, _) = Generate(xml, "oracle");

            Assert.Contains("<SelfContained>true</SelfContained>", csproj);
            var root = LoadGenerated(csproj);
            var group = root.PropertyGroups.FirstOrDefault(g =>
                g.Children.OfType<ProjectPropertyElement>().Any(p => p.Name == "SelfContained"));
            Assert.NotNull(group);
            Assert.Equal(string.Empty, group!.Condition);
        }

        [Fact]
        public void TestUnknownProfileNameThrowsWithAvailableList()
        {
            // TASK-018: silent fall-through to normal generation on a typo'd profile
            // name was the old behavior; it must now fail loudly and self-document.
            var ex = Assert.Throws<InvalidOperationException>(() => Generate(DocTemplate, "nope"));
            Assert.Contains("nope", ex.Message);
            Assert.Contains("oracle", ex.Message); // the available profile is listed
            Assert.Contains("Available profile(s)", ex.Message);
        }

        [Fact]
        public void TestProfileRequestedWithNoProfilesInDocumentThrows()
        {
            string xml = DocTemplate.Replace(@"  <PublishProfiles>
    <Profile name=""oracle"" outputDirectory=""publish/oracle"" trimBinaries=""true"" selfContained=""true"" runtimeIdentifier=""win-x64"" singleFile=""true"" configuration=""Release"">
      <IncludeProject name=""MyApp"" />
    </Profile>
  </PublishProfiles>
", "");
            var ex = Assert.Throws<InvalidOperationException>(() => Generate(xml, "oracle"));
            Assert.Contains("(none defined in document)", ex.Message);
        }

        [Fact]
        public void TestNormalGenerationIgnoresProfileDefinitions()
        {
            // Profiles are opt-in: plain generation must not emit profile properties.
            var (csproj, _) = Generate(DocTemplate, null);
            Assert.DoesNotContain("<SelfContained>", csproj);
            Assert.DoesNotContain("<RuntimeIdentifier>", csproj);
            Assert.DoesNotContain("<PublishSingleFile>", csproj);
            Assert.DoesNotContain("<PublishTrimmed>", csproj);
        }

        [Fact]
        public void TestSelfContainedWithoutRuntimeIdentifierWarns()
        {
            string xml = DocTemplate.Replace(" runtimeIdentifier=\"win-x64\"", "");
            var (_, captured) = Generate(xml, "oracle");
            Assert.Contains("WARNING", captured);
            Assert.Contains("selfContained=true without a runtimeIdentifier", captured);
        }

        [Fact]
        public void TestExcludeGlobsPostProcessingRemovesMatchedFiles()
        {
            string outDir = Path.Combine(Path.GetTempPath(), "pbx-pubprof-globs-" + Guid.NewGuid());
            Directory.CreateDirectory(Path.Combine(outDir, "sub"));
            File.WriteAllText(Path.Combine(outDir, "app.dll"), "x");
            File.WriteAllText(Path.Combine(outDir, "app.pdb"), "x");
            File.WriteAllText(Path.Combine(outDir, "doc.xml"), "x");
            File.WriteAllText(Path.Combine(outDir, "sub", "nested.xml"), "x");
            File.WriteAllText(Path.Combine(outDir, "sub", "keep.txt"), "x");
            File.WriteAllText(Path.Combine(outDir, "sub", "other.txt"), "x");

            var originalOut = Console.Out;
            try
            {
                Console.SetOut(new StringWriter());
                PublishPostProcessor.ApplyExcludeGlobs(outDir, "*.pdb; *.xml; sub/keep.txt");
            }
            finally
            {
                Console.SetOut(originalOut);
            }

            var remaining = Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(outDir, f).Replace('\\', '/'))
                .OrderBy(f => f)
                .ToList();
            // "*.pdb"/"*.xml" are name patterns (match anywhere); "sub/keep.txt" is a
            // path pattern (matches only that relative path - other.txt must survive).
            Assert.Equal(new[] { "app.dll", "sub/other.txt" }, remaining);

            try { Directory.Delete(outDir, true); } catch { /* best effort */ }
        }

        [Fact]
        public void TestConfigAnchorPostProcessingRenamesAndWarnsOnMissingSource()
        {
            string outDir = Path.Combine(Path.GetTempPath(), "pbx-pubprof-anchor-" + Guid.NewGuid());
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "appsettings.json"), "{}");

            var profile = new PublishProfile { Name = "anchors" };
            profile.ConfigAnchors.Add(new ConfigAnchor { Source = "appsettings.json", Target = "cfg/renamed.json" });
            profile.ConfigAnchors.Add(new ConfigAnchor { Source = "missing.json", Target = "x.json" });
            profile.ConfigAnchors.Add(new ConfigAnchor { Source = "", Target = "" });

            var originalOut = Console.Out;
            var captured = new StringWriter();
            try
            {
                Console.SetOut(captured);
                PublishPostProcessor.ApplyConfigAnchors(outDir, profile);
            }
            finally
            {
                Console.SetOut(originalOut);
            }

            Assert.False(File.Exists(Path.Combine(outDir, "appsettings.json")));
            Assert.True(File.Exists(Path.Combine(outDir, "cfg", "renamed.json")));
            string warnings = captured.ToString();
            Assert.Contains("missing.json", warnings);   // missing source surfaced
            Assert.Contains("empty source/target", warnings); // empty anchor surfaced
            Assert.DoesNotContain("appsettings.json not found", warnings); // renamed source must not warn

            try { Directory.Delete(outDir, true); } catch { /* best effort */ }
        }
    }
}