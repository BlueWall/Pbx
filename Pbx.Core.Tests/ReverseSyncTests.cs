using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Pbx.Core;
using Xunit;

namespace Pbx.Core.Tests
{
    /// <summary>
    /// TASK-016 (oracle cycle): the reverse-engineering path
    /// (SyncToXml / SyncSolution) must capture hand-written SDK-style project
    /// files faithfully enough that the reverse-engineered prebuild.xml is
    /// schema-valid and regenerates semantically equivalent projects.
    /// </summary>
    [Collection("ConsoleIO")]
    public class ReverseSyncTests : IDisposable
    {
        private readonly string _root;

        public ReverseSyncTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "pbx-reverse-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch { /* best effort */ }
        }

        private string WriteProject(string relDir, string fileName, string content)
        {
            var dir = Path.Combine(_root, relDir);
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, fileName);
            File.WriteAllText(file, content);
            return relDir.Replace('\\', '/') + "/" + fileName;
        }

        private const string LibCsproj = @"<Project Sdk=""Microsoft.NET.Sdk"">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <Compile Remove=""excluded/**"" />
    <None Update=""data\sample.json"" CopyToOutputDirectory=""PreserveNewest"" />
  </ItemGroup>
</Project>";

        private const string ExeCsproj = @"<Project Sdk=""Microsoft.NET.Sdk"">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include=""..\Lib\Lib.csproj"" />
  </ItemGroup>
</Project>";

        private const string TestCsproj = @"<Project Sdk=""Microsoft.NET.Sdk"">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <IsTestProject>true</IsTestProject>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include=""Microsoft.NET.Test.Sdk"" Version=""17.6.0"" />
    <PackageReference Include=""xunit"" Version=""2.4.2"" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include=""..\Lib\Lib.csproj"" />
  </ItemGroup>
</Project>";

        private const string FixtureSln = @"Microsoft Visual Studio Solution File, Format Version 12.00
# Visual Studio Version 17
Project(""{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}"") = ""Lib"", ""Lib\Lib.csproj"", ""{11111111-1111-1111-1111-111111111111}""
EndProject
Project(""{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}"") = ""Exe"", ""Exe\Exe.csproj"", ""{22222222-2222-2222-2222-222222222222}""
EndProject
Project(""{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}"") = ""Tests"", ""Tests\Tests.csproj"", ""{33333333-3333-3333-3333-333333333333}""
EndProject
Global
EndGlobal";

        private string BootstrapDocument()
        {
            var doc = Path.Combine(_root, "prebuild.xml");
            File.WriteAllText(doc, SchemaContract.CreateTemplateXml());
            return doc;
        }

        private static XDocument LoadDoc(string doc) => XDocument.Load(doc);

        [Fact]
        public void SyncToXml_MapsProjectTypeFaithfully()
        {
            WriteProject("Lib", "Lib.csproj", LibCsproj);
            WriteProject("Exe", "Exe.csproj", ExeCsproj);
            WriteProject("Tests", "Tests.csproj", TestCsproj);
            var doc = BootstrapDocument();

            var generator = new Generator(_root);
            generator.SyncToXml(Path.Combine(_root, "Lib", "Lib.csproj"), doc);
            generator.SyncToXml(Path.Combine(_root, "Exe", "Exe.csproj"), doc);
            generator.SyncToXml(Path.Combine(_root, "Tests", "Tests.csproj"), doc);

            var xml = LoadDoc(doc);
            XNamespace ns = xml.Root!.GetDefaultNamespace();
            var types = xml.Descendants(ns + "Project")
                .ToDictionary(p => (string)p.Attribute("name")!, p => (string)p.Attribute("type")!);

            Assert.Equal("Library", types["Lib"]);
            Assert.Equal("Exe", types["Exe"]);
            Assert.Equal("Test", types["Tests"]);
        }

        [Fact]
        public void SyncToXml_ConfigurationCarriesPlatformAttribute()
        {
            WriteProject("Lib", "Lib.csproj", LibCsproj);
            var doc = BootstrapDocument();
            new Generator(_root).SyncToXml(Path.Combine(_root, "Lib", "Lib.csproj"), doc);

            var xml = LoadDoc(doc);
            XNamespace ns = xml.Root!.GetDefaultNamespace();
            var conf = xml.Descendants(ns + "Configuration")
                .Where(c => c.Parent!.Name == ns + "Project").Single();
            Assert.Equal("Debug", (string)conf.Attribute("name"));
            Assert.Equal("Any CPU", (string)conf.Attribute("platform"));
        }

        [Fact]
        public void SyncToXml_CapturesExclusionsAndCopySemantics()
        {
            WriteProject("Lib", "Lib.csproj", LibCsproj);
            var doc = BootstrapDocument();
            new Generator(_root).SyncToXml(Path.Combine(_root, "Lib", "Lib.csproj"), doc);

            var text = File.ReadAllText(doc);
            // Compile Remove "excluded/**" must survive as an Exclude under a Match
            Assert.Contains("excluded/**", text);
            Assert.Contains("<Exclude ", text);
            // None Update copy semantics must survive as a copyToOutput Match
            Assert.Contains("copyToOutput=\"PreserveNewest\"", text);
            Assert.Contains("sample.json", text);
        }

        [Fact]
        public void SyncToXml_OmitsAbsentOptions()
        {
            WriteProject("Lib", "Lib.csproj", LibCsproj);
            var doc = BootstrapDocument();
            new Generator(_root).SyncToXml(Path.Combine(_root, "Lib", "Lib.csproj"), doc);

            var xml = LoadDoc(doc);
            XNamespace ns = xml.Root!.GetDefaultNamespace();
            // The fixture declares no OutputPath/AllowUnsafeBlocks: the reverse
            // document must not invent option values.
            Assert.Empty(xml.Descendants(ns + "Options"));
        }

        [Fact]
        public void SyncSolution_ReflectsNameAndFrameworkVersion()
        {
            WriteProject("Lib", "Lib.csproj", LibCsproj);
            WriteProject("Exe", "Exe.csproj", ExeCsproj);
            WriteProject("Tests", "Tests.csproj", TestCsproj);
            var sln = Path.Combine(_root, "Fixture.sln");
            File.WriteAllText(sln, FixtureSln);
            var doc = BootstrapDocument();

            new Generator(_root).SyncSolution(sln, doc);

            var xml = LoadDoc(doc);
            XNamespace ns = xml.Root!.GetDefaultNamespace();
            var sol = xml.Descendants(ns + "Solution").Single();
            Assert.Equal("Fixture", (string)sol.Attribute("name"));
            Assert.Equal("net8_0", (string)sol.Attribute("frameworkVersion"));
        }

        [Fact]
        public void RoundTrip_HandWrittenToDocumentToGeneratedProjects()
        {
            WriteProject("Lib", "Lib.csproj", LibCsproj);
            WriteProject("Exe", "Exe.csproj", ExeCsproj);
            WriteProject("Tests", "Tests.csproj", TestCsproj);
            var sln = Path.Combine(_root, "Fixture.sln");
            File.WriteAllText(sln, FixtureSln);
            var doc = BootstrapDocument();

            var generator = new Generator(_root);
            generator.SyncSolution(sln, doc);

            // Forward generation from the reverse-engineered document
            var parser = new Parser();
            var definition = parser.Parse(doc);
            var originalOut = Console.Out;
            var captured = new StringWriter();
            try
            {
                Console.SetOut(captured);
                generator.Generate(definition);
            }
            finally
            {
                Console.SetOut(originalOut);
            }

            var lib = File.ReadAllText(Path.Combine(_root, "Lib", "Lib.csproj"));
            var exe = File.ReadAllText(Path.Combine(_root, "Exe", "Exe.csproj"));
            var tests = File.ReadAllText(Path.Combine(_root, "Tests", "Tests.csproj"));

            // TFM instruction survived via frameworkVersion
            Assert.Contains("<TargetFramework>net8.0</TargetFramework>", lib);
            // Exe-ness survived
            Assert.Contains("<OutputType>Exe</OutputType>", exe);
            // Test projects compile as libraries (no warning noise)
            Assert.Contains("<OutputType>Library</OutputType>", tests);
            Assert.DoesNotContain("WARNING: Options/OutputType value 'Test'", captured.ToString());
            // Compile exclusion survived
            Assert.Contains("excluded/**", lib);
            // Content copy semantics survived
            Assert.Contains("sample.json", lib);
            Assert.Contains("PreserveNewest", lib);
            // Project reference survived
            Assert.Contains("Lib.csproj", exe);
            // Package references survived
            Assert.Contains("Microsoft.NET.Test.Sdk", tests);
            Assert.Contains("xunit", tests);
        }
    }
}
