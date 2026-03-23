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
            }
        }

        private void GenerateProject(string solutionDir, ProjectDefinition projectDef, List<ProjectDefinition> allProjects)
        {
            var projectPath = Path.Combine(solutionDir, projectDef.Path);
            var projectFile = Path.Combine(projectPath, $"{projectDef.Name}.csproj");

            var root = ProjectRootElement.Create();
            root.Sdk = "Microsoft.NET.Sdk";

            var mainGroup = root.AddPropertyGroup();
            mainGroup.AddProperty("TargetFramework", "net8.0");
            mainGroup.AddProperty("OutputType", projectDef.Type == "Exe" ? "Exe" : "Library");
            mainGroup.AddProperty("ImplicitUsings", "disable");
            
            // Requested defaults from template
            mainGroup.AddProperty("AllowUnsafeBlocks", "True");
            mainGroup.AddProperty("AppendTargetFrameworkToOutputPath", "False");
            mainGroup.AddProperty("EnableDefaultItems", "true");

            // Add References
            ProcessReferences(root, solutionDir, projectDef, allProjects);

            // Smart Globbing and Manual Files
            ProcessFiles(root, projectPath, projectDef.Files);

            // Asset Management
            ProcessAssets(root, projectDef.Assets);

            root.Save(projectFile);
            Console.WriteLine($"Generated {projectFile}");
        }

        private void ProcessFiles(ProjectRootElement root, string projectPath, List<MatchDefinition> matches)
        {
            if (matches == null || matches.Count == 0) return;

            ProjectItemGroupElement? lastGroup = null;

            foreach (var match in matches)
            {
                if (IsIgnored(match.Path))
                {
                    Console.WriteLine($"WARNING: Match node targets ignored directory '{match.Path}'. Skipping.");
                    continue;
                }

                bool recurse = match.Recurse.Equals("true", StringComparison.OrdinalIgnoreCase);
                bool isDefaultCs = match.Pattern == "*.cs" && recurse && string.IsNullOrEmpty(match.Path);
                
                if (!isDefaultCs)
                {
                    if (lastGroup == null) lastGroup = root.AddItemGroup();
                    var itemType = match.BuildAction == "EmbeddedResource" ? "EmbeddedResource" : "Compile";
                    var glob = string.IsNullOrEmpty(match.Path) ? match.Pattern : Path.Combine(match.Path, match.Pattern);

                    if (recurse && !match.Pattern.Contains("**"))
                    {
                        glob = string.IsNullOrEmpty(match.Path) ? $"**/{match.Pattern}" : Path.Combine(match.Path, $"**/{match.Pattern}");
                    }

                    var item = lastGroup.AddItem(itemType, glob);
                }
            }
        }

        private void ProcessReferences(ProjectRootElement root, string solutionDir, ProjectDefinition projectDef, List<ProjectDefinition> allProjects)
        {
            if (projectDef.References.Count == 0 && projectDef.Type != "Test") return;

            var itemGroup = root.AddItemGroup();

            foreach (var reference in projectDef.References)
            {
                var targetProject = allProjects.FirstOrDefault(p => p.Name == reference.Name);
                if (targetProject != null)
                {
                    var refPath = Path.Combine(solutionDir, targetProject.Path, $"{targetProject.Name}.csproj");
                    var relativePath = Path.GetRelativePath(Path.Combine(solutionDir, projectDef.Path), refPath);
                    itemGroup.AddItem("ProjectReference", relativePath);
                    continue;
                }

                if (string.IsNullOrEmpty(reference.Path))
                {
                    itemGroup.AddItem("PackageReference", reference.Name).AddMetadata("Version", "1.0.0");
                }
                else
                {
                    var refItem = itemGroup.AddItem("Reference", reference.Name);
                    var hintPath = Path.Combine(reference.Path, $"{reference.Name}.dll");
                    refItem.AddMetadata("HintPath", hintPath);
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
