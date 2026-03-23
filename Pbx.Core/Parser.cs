using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Pbx.Core.Model;

namespace Pbx.Core
{
    public class Parser
    {
        private readonly HashSet<string> _visitedFiles = new();

        public PrebuildDefinition Parse(string filePath, bool isInclude = false)
        {
            filePath = Path.GetFullPath(filePath);
            if (!File.Exists(filePath))
            {
                if (isInclude)
                {
                    Console.WriteLine($"WARNING: Included file not found: {filePath}. Skipping.");
                    return new PrebuildDefinition();
                }
                throw new FileNotFoundException($"prebuild.xml not found at: {filePath}");
            }

            if (_visitedFiles.Contains(filePath))
            {
                Console.WriteLine($"WARNING: Circular inclusion detected: {filePath}. Skipping.");
                return new PrebuildDefinition();
            }

            _visitedFiles.Add(filePath);

            try
            {
                var doc = XDocument.Load(filePath);
                var root = doc.Root;
                if (root == null) return new PrebuildDefinition();

                var definition = new PrebuildDefinition();
                var baseDir = Path.GetDirectoryName(filePath) ?? "";

                if (root.Name.LocalName == "Prebuild")
                {
                    definition = ParsePrebuild(root);
                }
                else if (root.Name.LocalName == "Project")
                {
                    var projDef = ParseProject(root);
                    var sol = new SolutionDefinition { Name = "Default" };
                    sol.Projects.Add(projDef);
                    definition.Solutions.Add(sol);
                }

                var mergedSolutions = new List<SolutionDefinition>(definition.Solutions);

                // Process standard <Include> elements
                foreach (var includeEl in root.Elements().Where(e => e.Name.LocalName == "Include"))
                {
                    var fileAttr = includeEl.Attribute("file")?.Value;
                    if (string.IsNullOrEmpty(fileAttr)) continue;
                    var includePath = Path.Combine(baseDir, fileAttr);
                    var includedDef = Parse(includePath, isInclude: true);
                    MergeDefinitions(mergedSolutions, includedDef);
                }

                // Process Processing Instructions <?include file="..." ?>
                var pis = root.Nodes().OfType<XProcessingInstruction>().Where(pi => pi.Target == "include");
                foreach (var pi in pis)
                {
                    var match = System.Text.RegularExpressions.Regex.Match(pi.Data, @"file\s*=\s*[""']?([^""'\s>]+)[""']?");
                    if (match.Success)
                    {
                        var includeFile = match.Groups[1].Value;
                        if (!string.IsNullOrEmpty(includeFile))
                        {
                            if (includeFile.Contains('*') || includeFile.Contains('?'))
                            {
                                ProcessGlobInclude(baseDir, includeFile, mergedSolutions);
                            }
                            else
                            {
                                var includePath = Path.Combine(baseDir, includeFile);
                                var includedDef = Parse(includePath, isInclude: true);
                                MergeDefinitions(mergedSolutions, includedDef);
                            }
                        }
                    }
                }

                definition.Solutions = mergedSolutions;
                return definition;
            }
            finally
            {
                _visitedFiles.Remove(filePath);
            }
        }

        private PrebuildDefinition ParsePrebuild(XElement el)
        {
            var def = new PrebuildDefinition();
            foreach (var solEl in el.Elements().Where(e => e.Name.LocalName == "Solution"))
            {
                var sol = new SolutionDefinition
                {
                    Name = solEl.Attribute("name")?.Value ?? "",
                    Path = solEl.Attribute("path")?.Value ?? ""
                };
                foreach (var projEl in solEl.Elements().Where(e => e.Name.LocalName == "Project"))
                {
                    sol.Projects.Add(ParseProject(projEl));
                }
                def.Solutions.Add(sol);
            }
            return def;
        }

        private ProjectDefinition ParseProject(XElement projEl)
        {
            var proj = new ProjectDefinition
            {
                Name = projEl.Attribute("name")?.Value ?? "",
                Path = projEl.Attribute("path")?.Value ?? "",
                Type = projEl.Attribute("type")?.Value ?? "Library"
            };

            foreach (var refEl in projEl.Elements().Where(e => e.Name.LocalName == "Reference"))
            {
                proj.References.Add(new ReferenceDefinition
                {
                    Name = refEl.Attribute("name")?.Value ?? "",
                    Path = refEl.Attribute("path")?.Value ?? "",
                    LocalCopy = refEl.Attribute("localCopy")?.Value ?? "false"
                });
            }

            foreach (var refPathEl in projEl.Elements().Where(e => e.Name.LocalName == "ReferencePath"))
            {
                var val = refPathEl.Value?.Trim();
                if (!string.IsNullOrEmpty(val)) proj.ReferencePaths.Add(val);
            }

            var filesEl = projEl.Elements().FirstOrDefault(e => e.Name.LocalName == "Files");
            if (filesEl != null)
            {
                foreach (var matchEl in filesEl.Elements().Where(e => e.Name.LocalName == "Match"))
                {
                    var matchDef = new MatchDefinition
                    {
                        Path = matchEl.Attribute("path")?.Value ?? "",
                        Pattern = matchEl.Attribute("pattern")?.Value ?? "*",
                        Recurse = matchEl.Attribute("recurse")?.Value ?? "false",
                        BuildAction = matchEl.Attribute("buildAction")?.Value ?? "Compile",
                        OS = matchEl.Attribute("os")?.Value ?? "",
                        Link = matchEl.Elements().FirstOrDefault(e => e.Name.LocalName == "Link")?.Value ?? ""
                    };

                    foreach (var excludeEl in matchEl.Elements().Where(e => e.Name.LocalName == "Exclude"))
                    {
                        matchDef.Excludes.Add(new ExcludeDefinition
                        {
                            Name = excludeEl.Attribute("name")?.Value ?? "",
                            Pattern = excludeEl.Attribute("pattern")?.Value ?? ""
                        });
                    }

                    proj.Files.Add(matchDef);
                }
            }

            var assetsEl = projEl.Elements().FirstOrDefault(e => e.Name.LocalName == "Assets");
            if (assetsEl != null)
            {
                foreach (var includeEl in assetsEl.Elements().Where(e => e.Name.LocalName == "Include"))
                {
                    proj.Assets.Add(new AssetIncludeDefinition
                    {
                        Source = includeEl.Attribute("source")?.Value ?? "",
                        Destination = includeEl.Attribute("destination")?.Value ?? ""
                    });
                }
            }

            return proj;
        }

        private void MergeDefinitions(List<SolutionDefinition> target, PrebuildDefinition source)
        {
            foreach (var includedSol in source.Solutions)
            {
                var existingSol = target.FirstOrDefault(s => s.Name == includedSol.Name);
                if (existingSol != null)
                {
                    existingSol.Projects.AddRange(includedSol.Projects);
                }
                else
                {
                    target.Add(includedSol);
                }
            }
        }

        private void ProcessGlobInclude(string baseDir, string includeGlob, List<SolutionDefinition> mergedSolutions)
        {
             var parts = includeGlob.Split(new[] { '/', '\\' });
             ExpandGlob(baseDir, parts, 0, mergedSolutions);
        }

        private void ExpandGlob(string currentPath, string[] parts, int index, List<SolutionDefinition> mergedSolutions)
        {
            if (index == parts.Length)
            {
                if (File.Exists(currentPath))
                {
                    Console.WriteLine($"[Parser] Processing glob match: {currentPath}");
                    var includedDef = Parse(currentPath, isInclude: true);
                    MergeDefinitions(mergedSolutions, includedDef);
                }
                return;
            }

            var segment = parts[index];
            if (segment.Contains('*') || segment.Contains('?'))
            {
                 string searchDir = string.IsNullOrEmpty(currentPath) ? "." : currentPath;
                 if (!Directory.Exists(searchDir)) return;
                 
                 var matches = Directory.GetFileSystemEntries(searchDir, segment);
                 foreach(var match in matches)
                 {
                     ExpandGlob(match, parts, index + 1, mergedSolutions);
                 }
            }
            else
            {
                var nextPath = Path.Combine(currentPath, segment);
                ExpandGlob(nextPath, parts, index + 1, mergedSolutions);
            }
        }
    }
}
