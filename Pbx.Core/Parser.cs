using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Pbx.Core.Model;

namespace Pbx.Core
{
    public class Parser
    {
        private readonly HashSet<string> _visitedFiles = new();

        public PrebuildDefinition Parse(string filePath, bool isInclude = false, string? rootDir = null)
        {
            filePath = Path.GetFullPath(filePath);
            if (rootDir == null) rootDir = Path.GetDirectoryName(filePath) ?? "";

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

                // Validate schema version against embedded resources
                ValidateSchemaVersion(root);

                // Surface legacy options that are intentionally not modeled (audit F2)
                WarnLegacyOptions(root);

                var definition = new PrebuildDefinition();
                var baseDir = Path.GetDirectoryName(filePath) ?? "";
                var mergedSolutions = new List<SolutionDefinition>();

                if (root.Name.LocalName == "Prebuild")
                {
                    ParsePrebuild(root, baseDir, mergedSolutions, rootDir);
                    
                    // Parse DefaultTestFixtures at the top level
                    foreach (var defaultTestFixturesEl in root.Elements().Where(e => e.Name.LocalName == "DefaultTestFixtures"))
                    {
                        foreach (var pkgRefEl in defaultTestFixturesEl.Elements().Where(e => e.Name.LocalName == "PackageReference"))
                        {
                            definition.DefaultTestFixtures.Add(new PackageReferenceDefinition
                            {
                                Name = pkgRefEl.Attribute("Include")?.Value ?? "",
                                Version = pkgRefEl.Attribute("Version")?.Value ?? ""
                            });
                        }
                    }

                    // Parse PublishProfiles at the top level
                    foreach (var publishProfilesEl in root.Elements().Where(e => e.Name.LocalName == "PublishProfiles"))
                    {
                        foreach (var profileEl in publishProfilesEl.Elements().Where(e => e.Name.LocalName == "Profile"))
                        {
                            var profile = new PublishProfile
                            {
                                Name = profileEl.Attribute("name")?.Value ?? "",
                                OutputDirectory = profileEl.Attribute("outputDirectory")?.Value ?? "",
                                ExcludeGlobs = profileEl.Attribute("excludeGlobs")?.Value ?? "",
                                TrimBinaries = profileEl.Attribute("trimBinaries")?.Value == "true"
                            };

                            // Parse IncludeProject elements
                            foreach (var includeProjectEl in profileEl.Elements().Where(e => e.Name.LocalName == "IncludeProject"))
                            {
                                profile.IncludeProjects.Add(new IncludeProject
                                {
                                    Name = includeProjectEl.Attribute("name")?.Value ?? ""
                                });
                            }

                            // Parse ConfigAnchor elements
                            foreach (var configAnchorEl in profileEl.Elements().Where(e => e.Name.LocalName == "ConfigAnchor"))
                            {
                                profile.ConfigAnchors.Add(new ConfigAnchor
                                {
                                    Source = configAnchorEl.Attribute("source")?.Value ?? "",
                                    Target = configAnchorEl.Attribute("target")?.Value ?? ""
                                });
                            }

                            definition.PublishProfiles.Add(profile);
                        }
                    }
                }
                else if (root.Name.LocalName == "Project")
                {
                    var projDef = ParseProject(root, rootDir);
                    var sol = new SolutionDefinition { Name = "Default" };
                    sol.Projects.Add(projDef);
                    mergedSolutions.Add(sol);
                }

                // Also check for top-level includes outside of any element if they exist (rare)
                ProcessIncludes(root, baseDir, mergedSolutions, null);

                definition.Solutions = mergedSolutions;
                return definition;
            }
            finally
            {
                _visitedFiles.Remove(filePath);
            }
        }

        // Legacy prebuild options that exist in the 1.10 schema lineage but are
        // intentionally not emitted in SDK-style generation. Surfacing them keeps
        // input fidelity explicit rather than silently dropping elements (audit F2).
        private static readonly string[] LegacyUnmodeledOptions = { "UseCommonOutputDirectory" };

        private void WarnLegacyOptions(XElement root)
        {
            foreach (var name in LegacyUnmodeledOptions)
            {
                var count = root.Descendants().Count(e => e.Name.LocalName == name);
                if (count > 0)
                {
                    Console.WriteLine($"WARNING: <{name}> appears {count} time(s) in the prebuild document. " +
                        "It is a legacy MSBuild option that is intentionally not emitted in SDK-style " +
                        "project generation; in SDK-style projects it suppresses reference copying to " +
                        "per-project output directories.");
                }
            }
        }

        private void ValidateSchemaVersion(XElement root)
        {
            if (root.Name.LocalName != "Prebuild")
                return;

            var versionAttr = root.Attribute("version");
            if (versionAttr == null || string.IsNullOrEmpty(versionAttr.Value))
                return;

            var version = versionAttr.Value;
            var assemblyName = typeof(Parser).Assembly.GetName().Name;
            var resourceName = $"{assemblyName}.prebuild-{version}.xsd";

            var assembly = typeof(Parser).Assembly;
            using var stream = assembly.GetManifestResourceStream(resourceName);
            
            if (stream == null)
            {
                var available = string.Join(", ", AvailableSchemaVersions);
                throw new FileNotFoundException($"Schema Validation Error: The requested version '{version}' was not found. " +
                    $"Pbx embeds schema version(s): [{available}]. Update the prebuild.xml version attribute to match " +
                    "(see decision-001: strict matching, no fallback).");
            }
        }

        /// <summary>Schema versions embedded in this assembly, derived from prebuild-{version}.xsd resources.</summary>
        public static IReadOnlyList<string> AvailableSchemaVersions =>
            _availableSchemaVersions.Value;

        private static readonly Lazy<IReadOnlyList<string>> _availableSchemaVersions = new(() =>
        {
            var asm = typeof(Parser).Assembly;
            var prefix = asm.GetName().Name + ".prebuild-";
            return asm.GetManifestResourceNames()
                .Where(n => n.StartsWith(prefix) && n.EndsWith(".xsd"))
                .Select(n => n.Substring(prefix.Length, n.Length - prefix.Length - ".xsd".Length))
                .OrderBy(v => v, new VersionLikeComparer())
                .ToArray();
        });

        private sealed class VersionLikeComparer : IComparer<string>
        {
            public int Compare(string? x, string? y)
            {
                var px = (x ?? "").Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
                var py = (y ?? "").Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
                for (int i = 0; i < Math.Max(px.Length, py.Length); i++)
                {
                    var a = i < px.Length ? px[i] : 0;
                    var b = i < py.Length ? py[i] : 0;
                    if (a != b) return a.CompareTo(b);
                }
                return 0;
            }
        }

        private void ParsePrebuild(XElement el, string baseDir, List<SolutionDefinition> mergedSolutions, string rootDir)
        {
            foreach (var node in el.Nodes())
            {
                if (node is XElement childEl)
                {
                    if (childEl.Name.LocalName == "Solution")
                    {
                        var solName = childEl.Attribute("name")?.Value ?? "";
                        var existingSol = mergedSolutions.FirstOrDefault(s => s.Name == solName);
                        if (existingSol == null)
                        {
                            existingSol = new SolutionDefinition
                            {
                                Name = solName,
                                Path = childEl.Attribute("path")?.Value ?? ""
                            };
                            mergedSolutions.Add(existingSol);
                        }
                        ParseSolution(childEl, baseDir, existingSol, mergedSolutions, rootDir);
                    }
                    else if (childEl.Name.LocalName == "Include")
                    {
                        ProcessIncludeElement(childEl, baseDir, mergedSolutions, null, rootDir);
                    }
                }
                else if (node is XProcessingInstruction pi && pi.Target == "include")
                {
                    ProcessIncludePI(pi, baseDir, mergedSolutions, null, rootDir);
                }
            }
        }

        private void ParseSolution(XElement solEl, string baseDir, SolutionDefinition currentSol, List<SolutionDefinition> mergedSolutions, string rootDir)
        {
            foreach (var node in solEl.Nodes())
            {
                if (node is XElement childEl)
                {
                    if (childEl.Name.LocalName == "Project")
                    {
                        currentSol.Projects.Add(ParseProject(childEl, rootDir));
                    }
                    else if (childEl.Name.LocalName == "Include")
                    {
                        ProcessIncludeElement(childEl, baseDir, mergedSolutions, currentSol, rootDir);
                    }
                }
                else if (node is XProcessingInstruction pi && pi.Target == "include")
                {
                    ProcessIncludePI(pi, baseDir, mergedSolutions, currentSol, rootDir);
                }
            }
        }

        private void ProcessIncludes(XElement root, string baseDir, List<SolutionDefinition> mergedSolutions, SolutionDefinition? currentSol)
        {
            // This is a safety for includes that might be siblings of the root (though XDocument.Root usually prevents this)
            // or if we want to support includes at the very top of the file.
            // In our case, we already handle them in ParsePrebuild and ParseSolution.
        }

        private void ProcessIncludeElement(XElement includeEl, string baseDir, List<SolutionDefinition> mergedSolutions, SolutionDefinition? currentSol, string rootDir)
        {
            var fileAttr = includeEl.Attribute("file")?.Value;
            if (string.IsNullOrEmpty(fileAttr)) return;
            var includePath = Path.Combine(baseDir, fileAttr);
            var includedDef = Parse(includePath, true, rootDir);
            MergeDefinitions(mergedSolutions, includedDef, currentSol);
        }

        private void ProcessIncludePI(XProcessingInstruction pi, string baseDir, List<SolutionDefinition> mergedSolutions, SolutionDefinition? currentSol, string rootDir)
        {
            var match = System.Text.RegularExpressions.Regex.Match(pi.Data, @"file\s*=\s*[""']?([^""'\s>]+)[""']?");
            if (match.Success)
            {
                var includeFile = match.Groups[1].Value;
                if (!string.IsNullOrEmpty(includeFile))
                {
                    if (includeFile.Contains('*') || includeFile.Contains('?'))
                    {
                        ProcessGlobInclude(baseDir, includeFile, mergedSolutions, currentSol, rootDir);
                    }
                    else
                    {
                        var includePath = Path.Combine(baseDir, includeFile);
                        var includedDef = Parse(includePath, true, rootDir);
                        MergeDefinitions(mergedSolutions, includedDef, currentSol);
                    }
                }
            }
        }

        private ProjectDefinition ParseProject(XElement projEl, string rootDir)
        {
            var projPath = projEl.Attribute("path")?.Value ?? "";
            var absProjDir = Path.GetFullPath(Path.Combine(rootDir, projPath));

            var proj = new ProjectDefinition
            {
                Name = projEl.Attribute("name")?.Value ?? "",
                Path = projPath,
                Type = projEl.Attribute("type")?.Value ?? "Library"
            };

            foreach (var refEl in projEl.Elements().Where(e => e.Name.LocalName == "Reference"))
            {
                var pathAttr = refEl.Attribute("path");
                var refPath = pathAttr?.Value ?? "";

                proj.References.Add(new ReferenceDefinition
                {
                    Name = refEl.Attribute("name")?.Value ?? "",
                    Path = refPath,
                    LocalCopy = refEl.Attribute("localCopy")?.Value ?? "false",
                    HasPath = pathAttr != null
                });
            }

            foreach (var pkgRefEl in projEl.Elements().Where(e => e.Name.LocalName == "PackageReference"))
            {
                proj.PackageReferences.Add(new PackageReferenceDefinition
                {
                    Name = pkgRefEl.Attribute("Include")?.Value ?? "",
                    Version = pkgRefEl.Attribute("Version")?.Value ?? ""
                });
            }

            foreach (var refPathEl in projEl.Elements().Where(e => e.Name.LocalName == "ReferencePath"))
            {
                var val = refPathEl.Value?.Trim();
                if (!string.IsNullOrEmpty(val))
                {
                    proj.ReferencePaths.Add(val);
                }
            }

            var filesEl = projEl.Elements().FirstOrDefault(e => e.Name.LocalName == "Files");
            if (filesEl != null)
            {
                foreach (var matchEl in filesEl.Elements().Where(e => e.Name.LocalName == "Match"))
                {
                    var matchPath = matchEl.Attribute("path")?.Value ?? "";
                    // Match paths are usually relative to the project path in Generator, 
                    // but sometimes they might be relative to prebuild.xml. 
                    // Prebuild traditionally treats Match path relative to the PROJECT path.
                    // So we leave it as is for now, as Generator handles it.

                    var matchDef = new MatchDefinition
                    {
                        Path = matchPath,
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

        private void MergeDefinitions(List<SolutionDefinition> target, PrebuildDefinition source, SolutionDefinition? currentSol)
        {
            foreach (var includedSol in source.Solutions)
            {
                if (includedSol.Name == "Default" && currentSol != null)
                {
                    currentSol.Projects.AddRange(includedSol.Projects);
                    continue;
                }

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

        private void ProcessGlobInclude(string baseDir, string includeGlob, List<SolutionDefinition> mergedSolutions, SolutionDefinition? currentSol, string rootDir)
        {
             var parts = includeGlob.Split(new[] { '/', '\\' });
             ExpandGlob(baseDir, parts, 0, mergedSolutions, currentSol, rootDir);
        }

        private void ExpandGlob(string currentPath, string[] parts, int index, List<SolutionDefinition> mergedSolutions, SolutionDefinition? currentSol, string rootDir)
        {
            if (index == parts.Length)
            {
                if (File.Exists(currentPath))
                {
                    Console.WriteLine($"[Parser] Processing glob match: {currentPath}");
                    var includedDef = Parse(currentPath, true, rootDir);
                    MergeDefinitions(mergedSolutions, includedDef, currentSol);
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
                     ExpandGlob(match, parts, index + 1, mergedSolutions, currentSol, rootDir);
                 }
            }
            else
            {
                var nextPath = Path.Combine(currentPath, segment);
                ExpandGlob(nextPath, parts, index + 1, mergedSolutions, currentSol, rootDir);
            }
        }
    }
}