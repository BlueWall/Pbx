using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Build.Construction;
using Pbx.Core.Model;

namespace Pbx.Core
{
    public class Generator
    {
        private static readonly string[] IgnoreList = { "bin", "obj", ".git" };
        private readonly string _rootPath;

        private const string ProjectTypeId = "{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}";
        public bool DevMode { get; set; } = false;
        public bool StrictMode { get; set; } = false;
        private static readonly string DefaultNoWarn = "1591;0162;0168;0219;8981;0612;0618;0414;SYSLIB0011;SYSLIB0014;CA1416;SYSLIB0039";

        public Generator(string rootPath)
        {
            _rootPath = rootPath;
        }

        public void Generate(PrebuildDefinition definition)
        {
            foreach (var solution in definition.Solutions)
            {
                var solutionDir = Path.Combine(_rootPath, solution.Path);
                
                var allProjects = solution.Projects;
                foreach (var project in solution.Projects)
                {
                    GenerateProject(solutionDir, project, allProjects);
                }
                GenerateSolution(solutionDir, solution);
            }
        }

        private void GenerateSolution(string solutionDir, SolutionDefinition solution)
        {
            var slnPath = Path.Combine(solutionDir, $"{solution.Name}.sln");
            Console.WriteLine($"  -> Generating solution: {solution.Name}.sln");

            var sb = new StringBuilder();
            sb.AppendLine("Microsoft Visual Studio Solution File, Format Version 12.00");
            sb.AppendLine("# Visual Studio Version 17");
            sb.AppendLine("VisualStudioVersion = 17.0.31903.59");
            sb.AppendLine("MinimumVisualStudioVersion = 10.0.40219.1");

            foreach (var project in solution.Projects)
            {
                var guid = GuidFromName(project.Name);
                var projectPath = Path.Combine(project.Path, $"{project.Name}.csproj").Replace("/", "\\");
                sb.AppendLine($"Project(\"{ProjectTypeId}\") = \"{project.Name}\", \"{projectPath}\", \"{{{guid}}}\"");
                sb.AppendLine("EndProject");
            }

            sb.AppendLine("Global");
            sb.AppendLine("	GlobalSection(SolutionConfigurationPlatforms) = preSolution");
            sb.AppendLine("		Debug|Any CPU = Debug|Any CPU");
            sb.AppendLine("		Release|Any CPU = Release|Any CPU");
            sb.AppendLine("	EndGlobalSection");
            sb.AppendLine("	GlobalSection(ProjectConfigurationPlatforms) = postSolution");

            foreach (var project in solution.Projects)
            {
                var guid = GuidFromName(project.Name);
                sb.AppendLine($"		{{{guid}}}.Debug|Any CPU.ActiveCfg = Debug|Any CPU");
                sb.AppendLine($"		{{{guid}}}.Debug|Any CPU.Build.0 = Debug|Any CPU");
                sb.AppendLine($"		{{{guid}}}.Release|Any CPU.ActiveCfg = Release|Any CPU");
                sb.AppendLine($"		{{{guid}}}.Release|Any CPU.Build.0 = Release|Any CPU");
            }

            sb.AppendLine("	EndGlobalSection");
            sb.AppendLine("	GlobalSection(SolutionProperties) = preSolution");
            sb.AppendLine("		HideSolutionNode = FALSE");
            sb.AppendLine("	EndGlobalSection");
            sb.AppendLine("EndGlobal");

            File.WriteAllText(slnPath, sb.ToString());
            Console.WriteLine($"     Done. -> {slnPath}");
        }

        private string GuidFromName(string name)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(name));
            return new Guid(hash).ToString().ToUpper();
        }

        public void Clean(string rootPath)
        {
            var files = Directory.GetFiles(rootPath, "*.csproj", SearchOption.AllDirectories);
            foreach (var file in files)
            {
                Console.WriteLine($"  Removing: {file}");
                File.Delete(file);
            }
            var slnFiles = Directory.GetFiles(rootPath, "*.sln", SearchOption.AllDirectories);
            foreach (var file in slnFiles)
            {
                Console.WriteLine($"  Removing: {file}");
                File.Delete(file);
            }
        }

        private void GenerateProject(string solutionDir, ProjectDefinition projectDef, List<ProjectDefinition> allProjects)
        {
            try
            {
                string pDefPath = projectDef.Path ?? "";
                string pDefName = projectDef.Name ?? "";
                
                var projectPath = Path.Combine(solutionDir, pDefPath);
                var projectFile = Path.Combine(projectPath, $"{pDefName}.csproj");

                if (string.IsNullOrEmpty(pDefName))
                {
                    Console.WriteLine($"[ERROR] Found a project with NO NAME in solution directory '{solutionDir}'.");
                    return;
                }

                Console.WriteLine($"  -> Generating project: {pDefName} (Path: {pDefPath})");

                var root = ProjectRootElement.Create();
                root.Sdk = "Microsoft.NET.Sdk";

                var mainGroup = root.AddPropertyGroup();
                mainGroup.AddProperty("TargetFramework", "net8.0");
                mainGroup.AddProperty("OutputType", projectDef.Type == "Exe" ? "Exe" : "Library");
                mainGroup.AddProperty("ImplicitUsings", "disable");
                mainGroup.AddProperty("AllowUnsafeBlocks", "True");
                mainGroup.AddProperty("AppendTargetFrameworkToOutputPath", "False");
                mainGroup.AddProperty("EnableDefaultCompileItems", "true");
                mainGroup.AddProperty("GenerateAssemblyInfo", "false");
                mainGroup.AddProperty("EnableUnsafeBinaryFormatterSerialization", "true");
                
                if (!DevMode)
                {
                    mainGroup.AddProperty("NoWarn", DefaultNoWarn);
                }

                if (StrictMode)
                {
                    mainGroup.AddProperty("TreatWarningsAsErrors", "true");
                }

                var drawingGroup = root.AddItemGroup();
                drawingGroup.AddItem("PackageReference", "System.Drawing.Common").AddMetadata("Version", "8.0.0");

                ProcessReferences(root, solutionDir, projectDef, allProjects);
                ProcessFiles(root, projectPath, projectDef.Files);
                ProcessAssets(root, projectDef.Assets);

                root.Save(projectFile);
                Console.WriteLine($"     Done. -> {projectFile}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"FATAL ERROR in Project '{projectDef.Name}' (Path: '{projectDef.Path}')");
                Console.WriteLine($"     Trace Info: solutionDir='{solutionDir}'");
                Console.WriteLine($"     Exception Details: {ex.GetType().Name}: {ex.Message}");
                throw;
            }
        }

        private void ProcessFiles(ProjectRootElement root, string projectPath, List<MatchDefinition> matches)
        {
            if (matches == null || matches.Count == 0)
            {
                // Default behavior: Include all *.cs files recursively if nothing is specified
                matches = new List<MatchDefinition> { new MatchDefinition { Pattern = "*.cs", Recurse = "true" } };
            }

            ProjectItemGroupElement? defaultGroup = null;
            Dictionary<string, ProjectItemGroupElement> osGroups = new Dictionary<string, ProjectItemGroupElement>();

            foreach (var match in matches)
            {
                string matchPath = string.IsNullOrEmpty(match.Path) ? "." : match.Path;

                if (IsIgnored(matchPath))
                {
                    Console.WriteLine($"WARNING: Match node targets ignored directory '{matchPath}'. Skipping.");
                    continue;
                }

                bool recurse = match.Recurse.Equals("true", StringComparison.OrdinalIgnoreCase);
                
                ProjectItemGroupElement currentGroup;
                if (!string.IsNullOrEmpty(match.OS))
                {
                    string os = match.OS.ToLower();
                    if (!osGroups.TryGetValue(os, out currentGroup))
                    {
                        currentGroup = root.AddItemGroup();
                        switch (os)
                        {
                            case "windows":
                                currentGroup.Condition = "$([MSBuild]::IsOSPlatform('Windows'))";
                                break;
                            case "linux":
                                currentGroup.Condition = "$([MSBuild]::IsOSPlatform('Linux'))";
                                break;
                            case "osx":
                                currentGroup.Condition = "$([MSBuild]::IsOSPlatform('OSX'))";
                                break;
                        }
                        osGroups[os] = currentGroup;
                    }
                }
                else
                {
                    if (defaultGroup == null) defaultGroup = root.AddItemGroup();
                    currentGroup = defaultGroup;
                }

                var itemType = string.IsNullOrEmpty(match.BuildAction) ? "Compile" : match.BuildAction;
                
                var glob = matchPath == "." ? match.Pattern : Path.Combine(matchPath, match.Pattern);

                if (recurse && !match.Pattern.Contains("**"))
                {
                    glob = matchPath == "." ? $"**/{match.Pattern}" : Path.Combine(matchPath, $"**/{match.Pattern}");
                }

                if (itemType == "Compile" && glob.Replace("\\", "/") == "**/*.cs" && string.IsNullOrEmpty(match.OS) && string.IsNullOrEmpty(match.Link))
                {
                    // Smart Globbing: Skip default glob if EnableDefaultCompileItems is true
                    continue;
                }

                var item = currentGroup.AddItem(itemType, glob.Replace("\\", "/"));

                if (!string.IsNullOrEmpty(match.Link))
                {
                    item.AddMetadata("Link", match.Link);
                    item.AddMetadata("CopyToOutputDirectory", "PreserveNewest");
                }
                
                var excludeList = new List<string> { "obj/**", "bin/**", "Tests/**", "**/obj/**", "**/bin/**", "**/Tests/**" };
                
                if (match.Excludes.Count > 0)
                {
                    foreach (var exc in match.Excludes)
                    {
                        var pattern = string.IsNullOrEmpty(exc.Pattern) ? exc.Name : exc.Pattern;
                        if (!string.IsNullOrEmpty(pattern))
                        {
                            if (!pattern.Contains("*"))
                            {
                                excludeList.Add($"**/{pattern}/**");
                                excludeList.Add($"{pattern}/**");
                                excludeList.Add($"{pattern}/*");
                            }
                            else
                            {
                                excludeList.Add(pattern);
                            }
                        }
                    }
                }
                
                item.Exclude = string.Join(";", excludeList.Distinct()).Replace("\\", "/");
            }
        }

        private void ProcessReferences(ProjectRootElement root, string solutionDir, ProjectDefinition projectDef, List<ProjectDefinition> allProjects)
        {
            if (projectDef.References.Count == 0 && projectDef.Type != "Test") return;

            var itemGroup = root.AddItemGroup();

            foreach (var reference in projectDef.References)
            {
                var refName = reference.Name;
                if (refName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    refName = refName.Substring(0, refName.Length - 4);
                }

                var targetProject = allProjects.FirstOrDefault(p => p.Name == refName || p.Name == reference.Name);
                if (targetProject != null)
                {
                    try
                    {
                        string pDefPath = projectDef.Path ?? "";
                        string tProjPath = targetProject.Path ?? "";
                        string tProjName = targetProject.Name ?? "";

                        var projDir = Path.Combine(solutionDir, pDefPath);
                        var refPath = Path.Combine(solutionDir, tProjPath, $"{tProjName}.csproj");
                        
                        if (!string.IsNullOrEmpty(projDir) && !string.IsNullOrEmpty(refPath))
                        {
                            var relativePath = Path.GetRelativePath(projDir, refPath);
                            itemGroup.AddItem("ProjectReference", relativePath.Replace("\\", "/"));
                        }
                    }
                    catch (Exception)
                    {
                        Console.WriteLine($"[FATAL-REF] Error while processing reference '{reference.Name}' in project '{projectDef.Name}'");
                        throw;
                    }
                    continue;
                }

                if (string.IsNullOrEmpty(reference.Path))
                {
                    // Try to resolve via ReferencePaths if path is empty
                    string resolvedPath = "";
                    foreach (var refPath in projectDef.ReferencePaths)
                    {
                        // Try both basename.dll and the original name if it has an extension
                        var dllFile = reference.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? reference.Name : $"{reference.Name}.dll";
                        var potentialPath = Path.Combine(solutionDir, projectDef.Path, refPath, dllFile);
                        if (File.Exists(potentialPath))
                        {
                            resolvedPath = refPath;
                            break;
                        }
                    }

                    var refItem = itemGroup.AddItem("PackageReference", refName);
                    if (!string.IsNullOrEmpty(resolvedPath))
                    {
                        var dllFile = reference.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? reference.Name : $"{reference.Name}.dll";
                        var hintPath = Path.Combine(resolvedPath, dllFile);
                        refItem.AddMetadata("HintPath", hintPath.Replace("\\", "/"));
                    }
                }
                else
                {
                    var refItem = itemGroup.AddItem("Reference", refName);
                    var dllFile = reference.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? reference.Name : $"{reference.Name}.dll";
                    var hintPath = Path.Combine(reference.Path, dllFile);
                    refItem.AddMetadata("HintPath", hintPath.Replace("\\", "/"));
                    refItem.AddMetadata("Private", "False");
                }
            }

            if (projectDef.Type == "Test")
            {
                itemGroup.AddItem("PackageReference", "Microsoft.NET.Test.Sdk").AddMetadata("Version", "17.8.0");
                itemGroup.AddItem("PackageReference", "NUnit").AddMetadata("Version", "3.14.0");
                itemGroup.AddItem("PackageReference", "NUnit3TestAdapter").AddMetadata("Version", "4.5.0");
            }
        }

        private void ProcessAssets(ProjectRootElement root, List<AssetIncludeDefinition> assets)
        {
            if (assets == null || assets.Count == 0) return;

            var itemGroup = root.AddItemGroup();
            foreach (var asset in assets)
            {
                if (string.IsNullOrEmpty(asset.Source)) continue;

                var contentItem = itemGroup.AddItem("Content", asset.Source);
                contentItem.AddMetadata("CopyToOutputDirectory", "PreserveNewest");
                contentItem.AddMetadata("CopyToPublishDirectory", "PreserveNewest");
                
                if (!string.IsNullOrEmpty(asset.Destination))
                {
                    contentItem.AddMetadata("Link", asset.Destination);
                }
            }
        }

        public void SyncSolution(string slnPath, string targetXmlPath)
        {
            if (!File.Exists(slnPath)) throw new FileNotFoundException("Solution file not found", slnPath);
            if (!File.Exists(targetXmlPath)) throw new FileNotFoundException("XML file not found", targetXmlPath);

            var sln = SolutionFile.Parse(slnPath);
            var slnDir = Path.GetDirectoryName(slnPath) ?? "";

            foreach (var proj in sln.ProjectsInOrder)
            {
                if (proj.ProjectType == SolutionProjectType.SolutionFolder) continue;
                var csprojPath = Path.Combine(slnDir, proj.RelativePath);
                SyncToXml(csprojPath, targetXmlPath);
            }
        }

        public void SyncToXml(string csprojPath, string targetXmlPath)
        {
            if (!File.Exists(csprojPath)) throw new FileNotFoundException("Project file not found", csprojPath);
            if (!File.Exists(targetXmlPath)) throw new FileNotFoundException("XML file not found", targetXmlPath);

            var projectName = Path.GetFileNameWithoutExtension(csprojPath);
            var xmlText = File.ReadAllText(targetXmlPath);
            
            string pattern = $@"<Project\s+[^>]*name=""{Regex.Escape(projectName)}""[^>]*>(.*?)</Project>";
            var match = Regex.Match(xmlText, pattern, RegexOptions.Singleline);

            if (!match.Success)
            {
                Console.WriteLine($"[Sync] Adding new project '{projectName}' to XML");
                var projectXml = BuildProjectXml(csprojPath, projectName);
                
                // Append to the end of the first <Solution> block
                string solPattern = @"(<Solution[^>]*>)(.*?)(</Solution>)";
                var solMatch = Regex.Match(xmlText, solPattern, RegexOptions.Singleline);
                if (solMatch.Success)
                {
                    var updatedSol = solMatch.Groups[1].Value + solMatch.Groups[2].Value + "    " + projectXml + "\n" + solMatch.Groups[3].Value;
                    xmlText = xmlText.Replace(solMatch.Value, updatedSol);
                }
                else
                {
                    // If no solution exists, we can't easily add it without knowing where. 
                    // But we can try to find <Prebuild> and add a default solution.
                    if (xmlText.Contains("</Prebuild>"))
                    {
                         xmlText = xmlText.Replace("</Prebuild>", $"  <Solution name=\"Default\">\n    {projectXml}\n  </Solution>\n</Prebuild>");
                    }
                }
            }
            else
            {
                var updatedProjectContent = BuildProjectXml(csprojPath, projectName, match.Groups[1].Value);
                xmlText = xmlText.Replace(match.Value, updatedProjectContent);
            }
            
            File.WriteAllText(targetXmlPath, xmlText);
            Console.WriteLine($"Synced {csprojPath} -> {targetXmlPath}");
        }

        private string BuildProjectXml(string csprojPath, string projectName, string existingInnerContent = "")
        {
            var root = ProjectRootElement.Open(csprojPath);
            var outputPath = root.Properties.FirstOrDefault(p => p.Name == "OutputPath")?.Value ?? "";
            var allowUnsafe = root.Properties.FirstOrDefault(p => p.Name == "AllowUnsafeBlocks")?.Value ?? "false";
            var references = root.Items.Where(i => i.ItemType == "Reference" || i.ItemType == "PackageReference" || i.ItemType == "ProjectReference").ToList();

            var sb = new StringBuilder();
            sb.AppendLine($"<Project name=\"{projectName}\" path=\"{Path.GetDirectoryName(csprojPath)}\" type=\"Library\">");
            sb.AppendLine("      <Configuration name=\"Debug\">");
            sb.AppendLine("        <Options>");
            sb.AppendLine($"          <OutputPath>{outputPath}</OutputPath>");
            sb.AppendLine($"          <AllowUnsafe>{allowUnsafe.ToLower()}</AllowUnsafe>");
            sb.AppendLine("        </Options>");
            sb.AppendLine("      </Configuration>");

            foreach (var r in references)
            {
                if (r.ItemType == "ProjectReference")
                {
                    var name = Path.GetFileNameWithoutExtension(r.Include);
                    sb.AppendLine($"      <Reference name=\"{name}\"/>");
                }
                else if (r.ItemType == "PackageReference")
                {
                    sb.AppendLine($"      <Reference name=\"{r.Include}\"/>");
                }
                else if (r.ItemType == "Reference")
                {
                    var hintPath = r.Metadata.FirstOrDefault(m => m.Name == "HintPath")?.Value;
                    if (!string.IsNullOrEmpty(hintPath))
                    {
                        var dir = Path.GetDirectoryName(hintPath)?.Replace("\\", "/");
                        sb.AppendLine($"      <Reference name=\"{r.Include}\" path=\"{dir}\"/>");
                    }
                }
            }

            // Preserving <Files> node if it exists
            if (!string.IsNullOrEmpty(existingInnerContent))
            {
                var filesMatch = Regex.Match(existingInnerContent, @"(<Files>.*?</Files>)", RegexOptions.Singleline);
                if (filesMatch.Success)
                {
                    sb.AppendLine($"      {filesMatch.Groups[1].Value.Trim()}");
                }
            }
            
            sb.Append("    </Project>");
            return sb.ToString();
        }

        private bool IsIgnored(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var parts = path.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Any(p => IgnoreList.Contains(p, StringComparer.OrdinalIgnoreCase));
        }
    }
}
