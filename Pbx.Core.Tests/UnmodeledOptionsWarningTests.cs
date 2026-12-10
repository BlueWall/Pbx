using System;
using System.IO;
using System.Linq;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// TASK-015 / audit H6: known-but-unmapped legacy option elements must warn
    /// as intentionally unmodeled - never silently drop.
    /// </summary>
    [Collection("ConsoleIO")]
    public class UnmodeledOptionsWarningTests
    {
        private static (string csproj, string captured) GenerateWithDocument(string xml)
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "pbx-h6-" + Guid.NewGuid() + ".xml");
            File.WriteAllText(tempFile, xml);
            string rootDir = Path.Combine(Path.GetTempPath(), "pbx-h6-gen-" + Guid.NewGuid());
            Directory.CreateDirectory(rootDir);
            var originalOut = Console.Out;
            var captured = new StringWriter();
            try
            {
                Console.SetOut(captured);
                var parser = new Parser();
                var definition = parser.Parse(tempFile);
                var generator = new Generator(rootDir);
                generator.Generate(definition);
                string csprojPath = Directory.GetFiles(rootDir, "MyApp.csproj", SearchOption.AllDirectories).Single();
                return (File.ReadAllText(csprojPath), captured.ToString());
            }
            finally
            {
                Console.SetOut(originalOut);
                try { Directory.Delete(rootDir, true); } catch { /* best effort */ }
                File.Delete(tempFile);
            }
        }

        private static string BuildDocument(string optionsBody)
        {
            // Per the 1.20 schema, <Options> is a child of <Configuration>, not of
            // <Project>; option elements live in configuration-conditional groups.
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<Prebuild version=\"1.20\" xmlns=\"http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd\">\n" +
                "  <Solution name=\"Default\" path=\".\" frameworkVersion=\"net8_0\">\n" +
                "    <Configuration name=\"Debug\" platform=\"Any CPU\">\n" +
                "      <Options>\n" + optionsBody + "\n      </Options>\n" +
                "    </Configuration>\n" +
                "    <Configuration name=\"Release\" platform=\"Any CPU\" />\n" +
                "    <Project name=\"MyApp\" path=\".\" type=\"Library\">\n" +
                "      <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                "      <Configuration name=\"Release\" platform=\"Any CPU\" />\n" +
                "    </Project>\n" +
                "  </Solution>\n" +
                "</Prebuild>";
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int count = 0, index = 0;
            while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        [Fact]
        public void TestKnownButUnmappedOptionsWarnExactlyOnceEach()
        {
            string doc = BuildDocument(
                "        <RunScript>legacy.cmd</RunScript>\n" +
                "        <BaseAddress>0x00400000</BaseAddress>\n" +
                "        <PreBuildEvent>echo hi</PreBuildEvent>\n" +
                "        <PostBuildEvent>echo done</PostBuildEvent>\n" +
                "        <GenerateDocumentation>true</GenerateDocumentation>\n" +
                "        <XmlDocFile>doc.xml</XmlDocFile>\n" +
                "        <KeyFile>mykey.snk</KeyFile>");
            var (_, captured) = GenerateWithDocument(doc);
            // Still-warned legacy options warn exactly once each...
            Assert.Equal(1, CountOccurrences(captured, "<RunScript> appears 1 time(s)"));
            Assert.Equal(1, CountOccurrences(captured, "<BaseAddress> appears 1 time(s)"));
            // ...while the schema 1.21 / TASK-026 modeled options no longer warn.
            Assert.DoesNotContain("<PreBuildEvent> appears", captured);
            Assert.DoesNotContain("<PostBuildEvent> appears", captured);
            Assert.DoesNotContain("<GenerateDocumentation> appears", captured);
            Assert.DoesNotContain("<XmlDocFile> appears", captured);
            Assert.DoesNotContain("<KeyFile> appears", captured);
            // The reason text surfaces, making the drop explicit rather than silent.
            Assert.Contains("intentionally not emitted", captured);
        }

        [Fact]
        public void TestRepeatedUnmappedOptionWarnsOnceWithCount()
        {
            // xs:all permits each option at most once per <Options>, so exercise the
            // count aggregation across two configuration blocks instead.
            string doc = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<Prebuild version=\"1.20\" xmlns=\"http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd\">\n" +
                "  <Solution name=\"Default\" path=\".\" frameworkVersion=\"net8_0\">\n" +
                "    <Configuration name=\"Debug\" platform=\"Any CPU\">\n" +
                "      <Options>\n        <RunScript>legacy.cmd</RunScript>\n      </Options>\n" +
                "    </Configuration>\n" +
                "    <Configuration name=\"Release\" platform=\"Any CPU\">\n" +
                "      <Options>\n        <RunScript>other.cmd</RunScript>\n" +
                "        <RunPostBuildEvent>OnBuildSuccess</RunPostBuildEvent>\n      </Options>\n" +
                "    </Configuration>\n" +
                "    <Project name=\"MyApp\" path=\".\" type=\"Library\">\n" +
                "      <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                "      <Configuration name=\"Release\" platform=\"Any CPU\" />\n" +
                "    </Project>\n" +
                "  </Solution>\n" +
                "</Prebuild>";
            var (_, captured) = GenerateWithDocument(doc);
            // Two RunScript elements across configurations -> one warning line reporting the count.
            Assert.Equal(1, CountOccurrences(captured, "<RunScript> appears 2 time(s)"));
            Assert.Equal(1, CountOccurrences(captured, "<RunPostBuildEvent> appears 1 time(s)"));
        }

        [Fact]
        public void TestUnmappedOptionsDoNotAlterGeneratedCsproj()
        {
            // Warn-as-unmodeled must not change generated output: the options are
            // parsed into no model member, so the csproj stays clean.
            string doc = BuildDocument("        <RegisterComInterop>true</RegisterComInterop>");
            var (csproj, captured) = GenerateWithDocument(doc);
            Assert.Contains("<RegisterComInterop> appears 1 time(s)", captured);
            Assert.DoesNotContain("RegisterComInterop", csproj);
        }
    }
}
