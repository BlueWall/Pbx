using NUnit.Framework;
using Pbx.Core;
using Pbx.Core.Model;
using System.IO;
using System.Linq;
using Microsoft.Build.Construction;

namespace Pbx.Tests
{
    [TestFixture]
    public class GeneratorTests
    {
        private string _testDir;

        [SetUp]
        public void SetUp()
        {
            _testDir = Path.Combine(Path.GetTempPath(), "PbxTests");
            if (Directory.Exists(_testDir)) Directory.Delete(_testDir, true);
            Directory.CreateDirectory(_testDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_testDir)) Directory.Delete(_testDir, true);
        }

        [Test]
        public void TestGenerator_BasicSdkVersion()
        {
            var gen = new Generator(_testDir);
            var def = new PrebuildDefinition();
            var sol = new SolutionDefinition { Name = "TestSol", Path = "./" };
            var proj = new ProjectDefinition { Name = "TestProj", Path = "Src" };
            sol.Projects.Add(proj);
            def.Solutions.Add(sol);

            Directory.CreateDirectory(Path.Combine(_testDir, "Src"));
            gen.Generate(def);

            var projFile = Path.Combine(_testDir, "Src", "TestProj.csproj");
            Assert.IsTrue(File.Exists(projFile));

            var root = ProjectRootElement.Open(projFile);
            Assert.AreEqual("Microsoft.NET.Sdk", root.Sdk);
            
            var tfm = root.Properties.FirstOrDefault(p => p.Name == "TargetFramework");
            Assert.IsNotNull(tfm);
            Assert.AreEqual("net8.0", tfm.Value);

            var unsafeBlocks = root.Properties.FirstOrDefault(p => p.Name == "AllowUnsafeBlocks");
            Assert.IsNotNull(unsafeBlocks);
            Assert.AreEqual("True", unsafeBlocks.Value);
        }

        [Test]
        public void TestGenerator_IgnoreListWarning()
        {
            var gen = new Generator(_testDir);
            var proj = new ProjectDefinition { Name = "IgnoreTest", Path = "Src" };
            var match = new MatchDefinition { Path = "bin", Pattern = "*.dll" };
            proj.Files.Add(match);
            
            var sol = new SolutionDefinition { Name = "TestSol", Path = "./" };
            sol.Projects.Add(proj);
            var def = new PrebuildDefinition();
            def.Solutions.Add(sol);

            Directory.CreateDirectory(Path.Combine(_testDir, "Src"));
            
            var standardOut = Console.Out;
            try
            {
                using (var sw = new StringWriter())
                {
                    Console.SetOut(sw);
                    gen.Generate(def);
                    var output = sw.ToString();
                    Assert.IsTrue(output.Contains("WARNING: Match node targets ignored directory 'bin'"));
                }
            }
            finally
            {
                Console.SetOut(standardOut);
            }

            var projFile = Path.Combine(_testDir, "Src", "IgnoreTest.csproj");
            var root = ProjectRootElement.Open(projFile);
            
            // Should NOT have an item group with bin/*.dll
            Assert.IsFalse(root.Items.Any(i => i.Include.Contains("bin/")));
        }

        [Test]
        public void TestGenerator_SmartGlobbing_Cs_Ignored()
        {
            var gen = new Generator(_testDir);
            var proj = new ProjectDefinition { Name = "SmartTest", Path = "Src" };
            var match = new MatchDefinition { Pattern = "*.cs", Recurse = "true" }; // Default SDK behavior
            proj.Files.Add(match);
            
            var sol = new SolutionDefinition { Name = "TestSol", Path = "./" };
            sol.Projects.Add(proj);
            var def = new PrebuildDefinition();
            def.Solutions.Add(sol);

            Directory.CreateDirectory(Path.Combine(_testDir, "Src"));
            gen.Generate(def);

            var projFile = Path.Combine(_testDir, "Src", "SmartTest.csproj");
            var root = ProjectRootElement.Open(projFile);
            
            // Should NOT have explicit Compile item for **/*.cs because we leverage implicit compilation
            Assert.IsFalse(root.Items.Any(i => i.ItemType == "Compile" && i.Include == "**/*.cs"));
        }

        [Test]
        public void TestGenerator_Assets()
        {
            var gen = new Generator(_testDir);
            var proj = new ProjectDefinition { Name = "AssetTest", Path = "Src" };
            proj.Assets.Add(new AssetIncludeDefinition { 
                Source = "../Assets/Native/libopenbios.so", 
                Destination = "libopenbios.so" 
            });
            proj.Assets.Add(new AssetIncludeDefinition { 
                Source = "../Assets/Textures/*.png"
            });
            
            var sol = new SolutionDefinition { Name = "TestSol", Path = "./" };
            sol.Projects.Add(proj);
            var def = new PrebuildDefinition();
            def.Solutions.Add(sol);

            Directory.CreateDirectory(Path.Combine(_testDir, "Src"));
            gen.Generate(def);

            var projFile = Path.Combine(_testDir, "Src", "AssetTest.csproj");
            var root = ProjectRootElement.Open(projFile);
            
            var soItem = root.Items.FirstOrDefault(i => i.Include == "../Assets/Native/libopenbios.so");
            Assert.IsNotNull(soItem);
            Assert.AreEqual("Content", soItem.ItemType);
            Assert.AreEqual("libopenbios.so", soItem.Metadata.First(m => m.Name == "Link").Value);
            Assert.AreEqual("PreserveNewest", soItem.Metadata.First(m => m.Name == "CopyToPublishDirectory").Value);

            var pngItem = root.Items.FirstOrDefault(i => i.Include == "../Assets/Textures/*.png");
            Assert.IsNotNull(pngItem);
            Assert.AreEqual("Content", pngItem.ItemType);
            Assert.AreEqual("PreserveNewest", pngItem.Metadata.First(m => m.Name == "CopyToPublishDirectory").Value);
        }

        [Test]
        public void TestGenerator_StrategicReferences()
        {
            var gen = new Generator(_testDir);
            var def = new PrebuildDefinition();
            var sol = new SolutionDefinition { Name = "TestSol", Path = "./" };
            
            var proj1 = new ProjectDefinition { Name = "CoreProj", Path = "Core" };
            var proj2 = new ProjectDefinition { Name = "AppProj", Path = "App" };
            var testProj = new ProjectDefinition { Name = "TestProj", Path = "Tests", Type = "Test" };
            
            // The Bridge: Internal reference
            proj2.References.Add(new ReferenceDefinition { Name = "CoreProj" });
            
            // The House: Package reference
            proj2.References.Add(new ReferenceDefinition { Name = "Newtonsoft.Json" });
            
            // The Cave: Local hint path
            proj2.References.Add(new ReferenceDefinition { Name = "CustomDir", Path = "../bin", HasPath = true });
            
            sol.Projects.Add(proj1);
            sol.Projects.Add(proj2);
            sol.Projects.Add(testProj);
            def.Solutions.Add(sol);

            Directory.CreateDirectory(Path.Combine(_testDir, "Core"));
            Directory.CreateDirectory(Path.Combine(_testDir, "App"));
            Directory.CreateDirectory(Path.Combine(_testDir, "Tests"));
            
            gen.Generate(def);

            var appProjFile = Path.Combine(_testDir, "App", "AppProj.csproj");
            var root = ProjectRootElement.Open(appProjFile);
            
            // Verify Bridge
            Assert.IsTrue(root.Items.Any(i => i.ItemType == "ProjectReference" && i.Include.Contains("CoreProj.csproj")));
            
            // Verify House
            Assert.IsTrue(root.Items.Any(i => i.ItemType == "Reference" && i.Include == "Newtonsoft.Json"));
            
            // Verify Cave
            var caveRef = root.Items.FirstOrDefault(i => i.ItemType == "Reference" && i.Include == "CustomDir");
            Assert.IsNotNull(caveRef);
            Assert.IsTrue(caveRef.Metadata.Any(m => m.Name == "HintPath" && m.Value.Contains("CustomDir.dll")));

            // Verify TDD Harness
            var testProjFile = Path.Combine(_testDir, "Tests", "TestProj.csproj");
            var testRoot = ProjectRootElement.Open(testProjFile);
            Assert.IsTrue(testRoot.Items.Any(i => i.ItemType == "PackageReference" && i.Include == "NUnit"));
            Assert.IsTrue(testRoot.Items.Any(i => i.ItemType == "PackageReference" && i.Include == "Microsoft.NET.Test.Sdk"));
        }

        [Test]
        public void TestGenerator_Sync()
        {
            var gen = new Generator(_testDir);
            
            // 1. Create a dummy prebuild.xml
            var xmlPath = Path.Combine(_testDir, "prebuild.xml");
            var xmlContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.10.xsd"" version=""1.10"">
  <Solution name=""TestSol"" path=""./"">
    <Project name=""SyncProj"" path=""Src"" type=""Library"">
      <Configuration name=""Debug"">
        <Options>
          <OutputPath>bin/Debug</OutputPath>
        </Options>
      </Configuration>
      <Reference name=""OldRef""/>
      <Files>
        <Match pattern=""*.cs"" recurse=""true""/>
      </Files>
    </Project>
  </Solution>
</Prebuild>";
            File.WriteAllText(xmlPath, xmlContent);

            // 2. Create a modified .csproj
            var projDir = Path.Combine(_testDir, "Src");
            Directory.CreateDirectory(projDir);
            var csprojPath = Path.Combine(projDir, "SyncProj.csproj");
            
            var root = ProjectRootElement.Create();
            root.AddProperty("OutputPath", "bin/NewOutput");
            root.AddProperty("AllowUnsafeBlocks", "true");
            root.AddItem("PackageReference", "NewPackage");
            root.AddItem("Reference", "LocalRef").AddMetadata("HintPath", "../bin/LocalRef.dll");
            root.Save(csprojPath);

            // 3. Sync
            gen.SyncToXml(csprojPath, xmlPath);

            // 4. Verify XML
            var updatedXml = File.ReadAllText(xmlPath);
            Assert.IsTrue(updatedXml.Contains("<OutputPath>bin/NewOutput</OutputPath>"));
            Assert.IsTrue(updatedXml.Contains("<AllowUnsafe>true</AllowUnsafe>"));
            Assert.IsTrue(updatedXml.Contains("<Reference name=\"NewPackage\"/>"));
            Assert.IsTrue(updatedXml.Contains("<Reference name=\"LocalRef\" path=\"../bin\"/>"));
            
            // Ensure Files were preserved
            Assert.IsTrue(updatedXml.Contains("<Match pattern=\"*.cs\" recurse=\"true\"/>"));
        }

        [Test]
        public void TestGenerator_SyncSolution()
        {
            var gen = new Generator(_testDir);
            
            // 1. Create a dummy prebuild.xml
            var xmlPath = Path.Combine(_testDir, "prebuild.xml");
            var xmlContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild xmlns=""http://dnpb.sourceforge.net/schemas/prebuild-1.10.xsd"" version=""1.10"">
  <Solution name=""TestSln"" path=""./"">
    <Project name=""ExistingProj"" path=""Src/Existing"" type=""Library"">
      <Reference name=""OldRef""/>
    </Project>
  </Solution>
</Prebuild>";
            File.WriteAllText(xmlPath, xmlContent);

            // 2. Create projects and solution
            var existingDir = Path.Combine(_testDir, "Src", "Existing");
            var newDir = Path.Combine(_testDir, "Src", "New");
            Directory.CreateDirectory(existingDir);
            Directory.CreateDirectory(newDir);

            var existingProj = Path.Combine(existingDir, "ExistingProj.csproj");
            var newProj = Path.Combine(newDir, "NewProj.csproj");

            var root1 = ProjectRootElement.Create();
            root1.AddItem("PackageReference", "ExistingPackage");
            root1.Save(existingProj);

            var root2 = ProjectRootElement.Create();
            root2.AddItem("PackageReference", "NewPackage");
            root2.Save(newProj);

            var slnPath = Path.Combine(_testDir, "Test.sln");
            // Simplified SLN format for SolutionFile.Parse (needs enough to be valid)
            var slnContent = $@"
Microsoft Visual Studio Solution File, Format Version 12.00
# Visual Studio 15
Project(""{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}"") = ""ExistingProj"", ""Src\Existing\ExistingProj.csproj"", ""{{00000000-0000-0000-0000-000000000000}}""
EndProject
Project(""{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}"") = ""NewProj"", ""Src\New\NewProj.csproj"", ""{{11111111-1111-1111-1111-111111111111}}""
EndProject
";
            File.WriteAllText(slnPath, slnContent);

            // 3. Sync Solution
            gen.SyncSolution(slnPath, xmlPath);

            // 4. Verify XML
            var updatedXml = File.ReadAllText(xmlPath);
            Assert.IsTrue(updatedXml.Contains("<Project name=\"ExistingProj\""));
            Assert.IsTrue(updatedXml.Contains("<Reference name=\"ExistingPackage\"/>"));
            Assert.IsTrue(updatedXml.Contains("<Project name=\"NewProj\""));
            Assert.IsTrue(updatedXml.Contains("<Reference name=\"NewPackage\"/>"));
        }

        [Test]
        public void TestGenerator_OSSpecificMatches()
        {
            var gen = new Generator(_testDir);
            var proj = new ProjectDefinition { Name = "OSTest", Path = "Src" };
            
            // Windows-specific compile
            proj.Files.Add(new MatchDefinition { 
                Pattern = "Win/*.cs", 
                OS = "windows" 
            });
            
            // Linux-specific compile
            proj.Files.Add(new MatchDefinition { 
                Pattern = "Lin/*.cs", 
                OS = "linux" 
            });
            
            // OSX-specific content
            proj.Files.Add(new MatchDefinition { 
                Pattern = "Mac/*.plist", 
                OS = "osx",
                BuildAction = "Content"
            });
            
            // Shared compile
            proj.Files.Add(new MatchDefinition { 
                Pattern = "Shared/*.cs"
            });

            var sol = new SolutionDefinition { Name = "TestSol", Path = "./" };
            sol.Projects.Add(proj);
            var def = new PrebuildDefinition();
            def.Solutions.Add(sol);

            Directory.CreateDirectory(Path.Combine(_testDir, "Src"));
            gen.Generate(def);

            var projFile = Path.Combine(_testDir, "Src", "OSTest.csproj");
            var root = ProjectRootElement.Open(projFile);
            
            // Verify Windows group
            var winGroup = root.ItemGroups.FirstOrDefault(g => g.Condition == "$([MSBuild]::IsOSPlatform('Windows'))");
            Assert.IsNotNull(winGroup);
            Assert.IsTrue(winGroup.Items.Any(i => i.ItemType == "Compile" && i.Include == "Win/*.cs"));
            
            // Verify Linux group
            var linGroup = root.ItemGroups.FirstOrDefault(g => g.Condition == "$([MSBuild]::IsOSPlatform('Linux'))");
            Assert.IsNotNull(linGroup);
            Assert.IsTrue(linGroup.Items.Any(i => i.ItemType == "Compile" && i.Include == "Lin/*.cs"));
            
            // Verify OSX group
            var macGroup = root.ItemGroups.FirstOrDefault(g => g.Condition == "$([MSBuild]::IsOSPlatform('OSX'))");
            Assert.IsNotNull(macGroup);
            Assert.IsTrue(macGroup.Items.Any(i => i.ItemType == "Content" && i.Include == "Mac/*.plist"));
            
            // Verify Shared group (no condition) is null because standard compiles are not explicitly added
            var sharedGroup = root.ItemGroups.FirstOrDefault(g => string.IsNullOrEmpty(g.Condition) && g.Items.Any(i => i.Include == "Shared/*.cs"));
            Assert.IsNull(sharedGroup);
        }

        [Test]
        public void TestGenerator_LinkAndCopyToOutput()
        {
            var gen = new Generator(_testDir);
            var proj = new ProjectDefinition { Name = "LinkTest", Path = "Src" };
            
            // Link test
            proj.Files.Add(new MatchDefinition { 
                Pattern = "bin/System.Drawing.Common.dll.linux", 
                OS = "linux",
                BuildAction = "None",
                Link = "System.Drawing.Common.dll"
            });
            
            var sol = new SolutionDefinition { Name = "TestSol", Path = "./" };
            sol.Projects.Add(proj);
            var def = new PrebuildDefinition();
            def.Solutions.Add(sol);

            Directory.CreateDirectory(Path.Combine(_testDir, "Src"));
            gen.Generate(def);

            var projFile = Path.Combine(_testDir, "Src", "LinkTest.csproj");
            var root = ProjectRootElement.Open(projFile);
            
            var linGroup = root.ItemGroups.FirstOrDefault(g => g.Condition == "$([MSBuild]::IsOSPlatform('Linux'))");
            Assert.IsNotNull(linGroup);
            
            var item = linGroup.Items.FirstOrDefault(i => i.Include == "bin/System.Drawing.Common.dll.linux");
            Assert.IsNotNull(item);
            Assert.AreEqual("None", item.ItemType);
            
            var linkMeta = item.Metadata.FirstOrDefault(m => m.Name == "Link");
            Assert.IsNotNull(linkMeta);
            Assert.AreEqual("System.Drawing.Common.dll", linkMeta.Value);
            
            var copyMeta = item.Metadata.FirstOrDefault(m => m.Name == "CopyToOutputDirectory");
            Assert.IsNotNull(copyMeta);
            Assert.AreEqual("PreserveNewest", copyMeta.Value);
        }

        [Test]
        public void TestParser_LinkChildElement()
        {
            var xmlContent = @"
<Prebuild version=""1.0"">
  <Solution name=""TestSol"" path=""./"">
    <Project name=""LinkProj"" path=""Src"">
      <Files>
        <Match pattern=""bin/test.dll"" os=""linux"">
          <Link>final.dll</Link>
        </Match>
      </Files>
    </Project>
  </Solution>
</Prebuild>";
            var xmlPath = Path.Combine(_testDir, "test_link.xml");
            File.WriteAllText(xmlPath, xmlContent);

            var parser = new Parser();
            var def = parser.Parse(xmlPath);

            var proj = def.Solutions[0].Projects[0];
            var match = proj.Files[0];
            Assert.AreEqual("linux", match.OS);
            Assert.AreEqual("final.dll", match.Link);
        }

        [Test]
        public void TestGenerator_DevAndStrictModes()
        {
            var gen = new Generator(_testDir);
            var proj = new ProjectDefinition { Name = "ModeTest", Path = "Src" };
            var sol = new SolutionDefinition { Name = "TestSol", Path = "./" };
            sol.Projects.Add(proj);
            var def = new PrebuildDefinition();
            def.Solutions.Add(sol);

            Directory.CreateDirectory(Path.Combine(_testDir, "Src"));

            // Default mode
            gen.Generate(def);
            var root = ProjectRootElement.Open(Path.Combine(_testDir, "Src", "ModeTest.csproj"));
            var noWarn = root.Properties.FirstOrDefault(p => p.Name == "NoWarn")?.Value;
            Assert.AreEqual("1591;0162;0168;0219;8981;0612;0618;0414;SYSLIB0011;SYSLIB0014;CA1416;SYSLIB0039", noWarn);
            Assert.IsNull(root.Properties.FirstOrDefault(p => p.Name == "TreatWarningsAsErrors"));

            // Dev mode
            gen.DevMode = true;
            gen.Generate(def);
            root = ProjectRootElement.Open(Path.Combine(_testDir, "Src", "ModeTest.csproj"));
            Assert.IsNull(root.Properties.FirstOrDefault(p => p.Name == "NoWarn"));

            // Strict mode
            gen.StrictMode = true;
            gen.Generate(def);
            root = ProjectRootElement.Open(Path.Combine(_testDir, "Src", "ModeTest.csproj"));
            Assert.AreEqual("true", root.Properties.FirstOrDefault(p => p.Name == "TreatWarningsAsErrors")?.Value);
        }
    }
}
