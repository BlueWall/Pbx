using System;
using System.IO;
using System.Text.RegularExpressions;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// platformVariants="true" on a &lt;Reference&gt;: the assembly ships in the
    /// common bin as {name}.dll.linux / {name}.dll.win variants. The generator
    /// must emit OS-conditional ItemGroups (IsOSPlatform Linux/OSX -> .linux,
    /// Windows -> .win) with HintPath metadata, replacing the legacy platform
    /// cp step (runprebuild.sh) with in-solution build instructions.
    /// </summary>
    public class PlatformVariantReferenceTests
    {
        private static (string csproj, string rootDir) Generate(string docXml, Action<string>? seedBin = null)
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "pbx-pvar-test-" + Guid.NewGuid().ToString("N") + ".xml");
            File.WriteAllText(tempFile, docXml);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-pvar-gen-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(rootDir);
            try
            {
                seedBin?.Invoke(rootDir);
                var parser = new Parser();
                var definition = parser.Parse(tempFile);
                var generator = new Generator(rootDir);
                generator.Generate(definition);
                string csprojPath = Path.Combine(rootDir, "MyApp.csproj");
                Assert.True(File.Exists(csprojPath), "Generated csproj not found at " + csprojPath);
                return (File.ReadAllText(csprojPath), rootDir);
            }
            finally
            {
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
                File.Delete(tempFile);
            }
        }

        private static string DocumentWithVariantReference(string referenceXml) =>
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<Prebuild version=\"1.20\" xmlns=\"http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd\">\n" +
            "  <Solution name=\"Default\" path=\".\">\n" +
            "    <Configuration name=\"Release\" platform=\"Any CPU\" />\n" +
            "    <Project name=\"MyApp\" path=\".\">\n" +
            "      <Configuration name=\"Release\" platform=\"Any CPU\" />\n" +
            referenceXml + "\n" +
            "    </Project>\n" +
            "  </Solution>\n" +
            "</Prebuild>";

        private static void SeedVariants(string rootDir)
        {
            string bin = Path.Combine(rootDir, "bin");
            Directory.CreateDirectory(bin);
            File.WriteAllText(Path.Combine(bin, "Widget.dll.linux"), "linux");
            File.WriteAllText(Path.Combine(bin, "Widget.dll.win"), "win");
        }

        [Fact]
        public void TestVariantReferenceEmitsConditionalGroupsResolvedViaReferencePath()
        {
            string xml = DocumentWithVariantReference(
                "      <ReferencePath>bin</ReferencePath>\n" +
                "      <Reference name=\"Widget\" platformVariants=\"true\" />");

            var (csproj, rootDir) = Generate(xml, SeedVariants);
            try
            {
                Assert.Contains("$([MSBuild]::IsOSPlatform('Linux'))", csproj);
                Assert.Contains("$([MSBuild]::IsOSPlatform('Windows'))", csproj);
                Assert.Matches(@"bin/Widget\.dll\.linux", csproj);
                Assert.Matches(@"bin/Widget\.dll\.win", csproj);
            }
            finally
            {
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
            }
        }

        [Fact]
        public void TestVariantReferenceWithExplicitPathUsesThatDirectory()
        {
            string xml = DocumentWithVariantReference(
                "      <Reference name=\"Widget\" path=\"libs\" platformVariants=\"true\" />");

            var (csproj, rootDir) = Generate(xml, root =>
            {
                string libs = Path.Combine(root, "libs");
                Directory.CreateDirectory(libs);
                File.WriteAllText(Path.Combine(libs, "Widget.dll.linux"), "linux");
                File.WriteAllText(Path.Combine(libs, "Widget.dll.win"), "win");
            });
            try
            {
                Assert.Matches(@"libs/Widget\.dll\.linux", csproj);
                Assert.Matches(@"libs/Widget\.dll\.win", csproj);
            }
            finally
            {
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
            }
        }

        [Fact]
        public void TestVariantReferenceEmitsRuntimeCopyTarget()
        {
            string xml = DocumentWithVariantReference(
                "      <ReferencePath>bin</ReferencePath>\n" +
                "      <Reference name=\"Widget\" platformVariants=\"true\" />");

            var (csproj, rootDir) = Generate(xml, SeedVariants);
            try
            {
                // The generator must place the plain-named runtime assembly in the
                // common bin via an AfterTargets="Build" copy target, replacing the
                // legacy platform cp step.
                Assert.Contains("CopyPlatformVariantAssemblies", csproj);
                Assert.Contains("AfterTargets=\"Build\"", csproj);
                Assert.Matches(@"DestinationFiles=""\$\(MSBuildProjectDirectory\)/bin/Widget\.dll""", csproj);
                Assert.Matches(@"SourceFiles=""\$\(MSBuildProjectDirectory\)/bin/Widget\.dll\.linux""[^>]*IsOSPlatform\('Linux'\)", csproj);
                Assert.Matches(@"SourceFiles=""\$\(MSBuildProjectDirectory\)/bin/Widget\.dll\.win""[^>]*IsOSPlatform\('Windows'\)", csproj);
            }
            finally
            {
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
            }
        }

        [Fact]
        public void TestExplicitVariantElementsArePassThroughVerbatim()
        {
            string xml = DocumentWithVariantReference(
                "      <ReferencePath>bin</ReferencePath>\n" +
                "      <Reference name=\"Widget\">\n" +
                "        <Variant condition=\"$([MSBuild]::IsOSPlatform('OSX'))\" file=\"Widget.dll.osx\" />\n" +
                "        <Variant condition=\"$([MSBuild]::IsOSPlatform('Windows'))\" file=\"Widget.dll.win\" />\n" +
                "      </Reference>");

            var (csproj, rootDir) = Generate(xml, root =>
            {
                string bin = Path.Combine(root, "bin");
                Directory.CreateDirectory(bin);
                File.WriteAllText(Path.Combine(bin, "Widget.dll.osx"), "osx");
                File.WriteAllText(Path.Combine(bin, "Widget.dll.win"), "win");
            });
            try
            {
                // The document's conditions and file names are emitted verbatim;
                // the engine contributes no opinion of its own (note the document
                // declares an .osx variant the shorthand preset never had).
                Assert.Contains("$([MSBuild]::IsOSPlatform('OSX'))", csproj);
                Assert.Matches(@"bin/Widget\.dll\.osx", csproj);
                Assert.DoesNotMatch(@"Widget\.dll\.linux", csproj);
                Assert.Matches(@"SourceFiles=""\$\(MSBuildProjectDirectory\)/bin/Widget\.dll\.osx""[^>]*IsOSPlatform\('OSX'\)", csproj);
                Assert.Matches(@"SourceFiles=""\$\(MSBuildProjectDirectory\)/bin/Widget\.dll\.win""[^>]*IsOSPlatform\('Windows'\)", csproj);
            }
            finally
            {
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
            }
        }

        [Fact]
        public void TestExplicitVariantsOverrideShorthandAttribute()
        {
            string xml = DocumentWithVariantReference(
                "      <ReferencePath>bin</ReferencePath>\n" +
                "      <Reference name=\"Widget\" platformVariants=\"true\">\n" +
                "        <Variant condition=\"$([MSBuild]::IsOSPlatform('OSX'))\" file=\"Widget.dll.osx\" />\n" +
                "      </Reference>");

            var (csproj, rootDir) = Generate(xml, root =>
            {
                string bin = Path.Combine(root, "bin");
                Directory.CreateDirectory(bin);
                File.WriteAllText(Path.Combine(bin, "Widget.dll.osx"), "osx");
                File.WriteAllText(Path.Combine(bin, "Widget.dll.linux"), "linux");
                File.WriteAllText(Path.Combine(bin, "Widget.dll.win"), "win");
            });
            try
            {
                // Explicit <Variant> children replace (not merge with) the shorthand
                // expansion: only the declared variant is emitted.
                Assert.Matches(@"bin/Widget\.dll\.osx", csproj);
                Assert.DoesNotMatch(@"Widget\.dll\.linux", csproj);
                Assert.DoesNotMatch(@"Widget\.dll\.win", csproj);
            }
            finally
            {
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
            }
        }

        [Fact]
        public void TestNonVariantReferenceUnaffected()
        {
            string xml = DocumentWithVariantReference(
                "      <ReferencePath>bin</ReferencePath>\n" +
                "      <Reference name=\"Widget\" />");

            var (csproj, rootDir) = Generate(xml, SeedVariants);
            try
            {
                // Plain reference resolves the plain file name; no conditional groups
                // are introduced for it by the variant machinery.
                Assert.DoesNotMatch(@"Widget\.dll\.(linux|win)", csproj);
                Assert.DoesNotContain("CopyPlatformVariantAssemblies", csproj);
            }
            finally
            {
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
            }
        }
    }
}