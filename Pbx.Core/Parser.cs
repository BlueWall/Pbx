using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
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
                    Log.Info($"WARNING: Included file not found: {filePath}. Skipping.");
                    return new PrebuildDefinition();
                }
                throw new FileNotFoundException($"prebuild.xml not found at: {filePath}");
            }

            if (_visitedFiles.Contains(filePath))
            {
                Log.Info($"WARNING: Circular inclusion detected: {filePath}. Skipping.");
                return new PrebuildDefinition();
            }

            _visitedFiles.Add(filePath);

            try
            {
                var doc = XDocument.Load(filePath);
                var root = doc.Root;
                if (root == null) return new PrebuildDefinition();

                // Validate schema version and content against the embedded schema (audit F6)
                ValidateSchemaVersion(root, filePath);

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
                                TrimBinaries = profileEl.Attribute("trimBinaries")?.Value == "true",
                                SelfContained = profileEl.Attribute("selfContained")?.Value == "true",
                                RuntimeIdentifier = profileEl.Attribute("runtimeIdentifier")?.Value ?? "",
                                SingleFile = profileEl.Attribute("singleFile")?.Value == "true",
                                Configuration = profileEl.Attribute("configuration")?.Value ?? ""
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
        // input fidelity explicit rather than silently dropping elements (audit F2/F7).
        // Map: option element name -> reason it is not honored.
        private static readonly Dictionary<string, string> LegacyUnmodeledOptions = new()
        {
            ["UseCommonOutputDirectory"] =
                "in SDK-style projects it suppresses reference copying to per-project output directories",
            ["NoStdLib"] =
                "SDK-style projects always reference the shared framework; there is no equivalent",
            ["IncrementalBuild"] =
                "incremental build is default behavior in SDK-style projects; there is no direct property",
            ["Prefer32Bit"] =
                "legacy x86 targeting option; not applicable to net8.0 platform targets",
            // Audit H6 / TASK-015: schema-declared legacy options with no SDK-style
            // mapping yet. Being parser-known suppressed the unknown-option warning,
            // making them a latent silent-drop class. They now warn as intentionally
            // unmodeled; modeling one (and deleting its entry) is the path when a
            // document needs real support.
            ["PreBuildEvent"] =
                "legacy pre-build event command; SDK-style projects express build events as MSBuild targets, which Pbx does not yet generate",
            ["PostBuildEvent"] =
                "legacy post-build event command; SDK-style projects express build events as MSBuild targets, which Pbx does not yet generate",
            ["RunPostBuildEvent"] =
                "legacy post-build event run control; only meaningful with build events Pbx does not generate",
            ["RunScript"] =
                "legacy script execution hook; no direct SDK-style MSBuild equivalent",
            ["PreBuildEventArgs"] =
                "legacy argument payload for pre-build events Pbx does not generate",
            ["PostBuildEventArgs"] =
                "legacy argument payload for post-build events Pbx does not generate",
            ["GenerateDocumentation"] =
                "legacy documentation flag; the SDK-style equivalent GenerateDocumentationFile is not yet wired from the document",
            ["XmlDocFile"] =
                "legacy documentation file path; the SDK-style equivalent DocumentationFile is not yet wired from the document",
            ["RegisterComInterop"] =
                "legacy COM registration step; not applicable to managed SDK-style net8.0 generation",
            ["RemoveIntegerChecks"] =
                "legacy overflow-check control; the modeled CheckUnderflowOverflow option is its successor",
            ["BaseAddress"] =
                "legacy native base address; not applicable to managed SDK-style net8.0 generation",
            ["FileAlignment"] =
                "legacy native file alignment; not applicable to managed SDK-style net8.0 generation",
            ["KeyFile"] =
                "legacy strong-name key file; the SDK-style equivalents SignAssembly/AssemblyOriginatorKeyFile are not yet wired from the document"
        };

        // Option element names the parser recognizes and maps into OptionsDefinition.
        // Any other child of <Options> is surfaced as an unmodeled option (audit F7: no silent drops).
        private static readonly HashSet<string> KnownOptionElements = new(StringComparer.Ordinal)
        {
            "CompilerDefines", "OptimizeCode", "AllowUnsafe", "OutputPath", "DebugInformation",
            "SuppressWarnings", "AppendTargetFrameworkToOutputPath", "AppendRuntimeIdentifierToOutputPath",
            "CheckUnderflowOverflow", "WarningLevel", "WarningsAsErrors", "IncrementalBuild",
            "NoStdLib", "Prefer32Bit", "UseCommonOutputDirectory", "OutputType",
            // Schema-declared legacy options with no SDK-style mapping yet: they are
            // parser-known (the unknown-option warning stays quiet) and covered by
            // the LegacyUnmodeledOptions warning vocabulary (audit H6 / TASK-015),
            // so document usage warns as intentionally unmodeled instead of dropping:
            "PreBuildEvent", "PostBuildEvent", "RunPostBuildEvent", "RunScript",
            "PreBuildEventArgs", "PostBuildEventArgs", "GenerateDocumentation", "XmlDocFile",
            "RegisterComInterop", "RemoveIntegerChecks", "BaseAddress", "FileAlignment", "KeyFile"
        };

        private void WarnLegacyOptions(XElement root)
        {
            foreach (var kvp in LegacyUnmodeledOptions)
            {
                var name = kvp.Key;
                var count = root.Descendants().Count(e => e.Name.LocalName == name);
                if (count > 0)
                {
                    Log.Info($"WARNING: <{name}> appears {count} time(s) in the prebuild document. " +
                        "It is a legacy MSBuild option that is intentionally not emitted in SDK-style " +
                        $"project generation ({kvp.Value}).");
                }
            }

            // Surface any <Options> child element the parser does not recognize.
            var unknown = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var optionsEl in root.Descendants().Where(e => e.Name.LocalName == "Options"))
            {
                foreach (var child in optionsEl.Elements())
                {
                    var name = child.Name.LocalName;
                    if (!KnownOptionElements.Contains(name))
                        unknown[name] = unknown.TryGetValue(name, out var c) ? c + 1 : 1;
                }
            }
            foreach (var kvp in unknown)
            {
                Log.Info($"WARNING: <Options><{kvp.Key}> appears {kvp.Value} time(s) in the prebuild document " +
                    "but is not a recognized option element; it is not emitted in SDK-style generation.");
            }
        }

        private void ValidateSchemaVersion(XElement root, string filePath)
        {
            if (root.Name.LocalName != "Prebuild")
                return;

            var versionAttr = root.Attribute("version");
            if (versionAttr == null || string.IsNullOrEmpty(versionAttr.Value))
                return;

            var version = versionAttr.Value;

            // XSD_Version_Control policy: the minimum supported version is a hard floor.
            // A document below the floor is rejected with migration guidance even if a
            // matching schema happens to be embedded; documents at or above the floor
            // still require an exactly matching embedded schema (decision-001).
            if (SchemaContract.CompareVersions(version, SchemaContract.MinSupportedVersion) < 0)
            {
                var belowAvailable = string.Join(", ", AvailableSchemaVersions);
                throw new FileNotFoundException($"Schema Validation Error: The document schema version '{version}' is below the minimum supported version '{SchemaContract.MinSupportedVersion}'. " +
                    $"Pbx embeds schema version(s): [{belowAvailable}]. Migrate the prebuild.xml version attribute to a supported version.");
            }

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

            // Audit F6 / TASK-006 (decision-001): content is validated against the embedded schema.
            ValidateDocumentContent(filePath, version);
        }

        // Compiled schema sets are cached per version: XmlSchemaSet.Compile is the expensive
        // part; instance validation then costs only a validating read of the document (audit F6).
        private static readonly ConcurrentDictionary<string, XmlSchemaSet> _schemaSetCache = new();

        private static XmlSchemaSet GetCompiledSchemaSet(string version)
        {
            return _schemaSetCache.GetOrAdd(version, v =>
            {
                var assembly = typeof(Parser).Assembly;
                var resourceName = $"{assembly.GetName().Name}.prebuild-{v}.xsd";
                using var stream = assembly.GetManifestResourceStream(resourceName)
                    ?? throw new FileNotFoundException($"Schema resource not found: {resourceName}");
                var set = new XmlSchemaSet();
                set.ValidationEventHandler += (_, e) =>
                {
                    if (e.Severity == XmlSeverityType.Error)
                        throw e.Exception;
                };
                set.Add(null, XmlReader.Create(stream));
                set.Compile();
                return set;
            });
        }

        private static void ValidateDocumentContent(string filePath, string version)
        {
            var schemaSet = GetCompiledSchemaSet(version);
            var errors = new List<XmlSchemaException>();
            var settings = new XmlReaderSettings
            {
                ValidationType = ValidationType.Schema,
                Schemas = schemaSet
            };
            settings.ValidationEventHandler += (_, e) =>
            {
                if (e.Severity == XmlSeverityType.Error)
                    errors.Add(e.Exception);
            };
            using (var reader = XmlReader.Create(filePath, settings))
            {
                while (reader.Read()) { }
            }
            if (errors.Count > 0)
            {
                var messages = errors.Select(e => $"line {e.LineNumber}: {e.Message}").ToList();
                throw new SchemaValidationException(filePath, version, messages);
            }
        }

        /// <summary>Schema versions embedded in this assembly, derived from prebuild-{version}.xsd resources.</summary>
        public static IReadOnlyList<string> AvailableSchemaVersions =>
            _availableSchemaVersions.Value;

        /// <summary>
        /// Reads an embedded prebuild-{version}.xsd schema resource by version
        /// (backs `pbx /schema &lt;version&gt;`). Throws <see cref="FileNotFoundException"/>
        /// when the version is not embedded; the message lists what is.
        /// </summary>
        public static string ReadEmbeddedSchema(string version)
        {
            var asm = typeof(Parser).Assembly;
            var resourceName = asm.GetName().Name + ".prebuild-" + version + ".xsd";
            using var stream = asm.GetManifestResourceStream(resourceName)
                ?? throw new FileNotFoundException(
                    $"Schema version '{version}' is not embedded. " +
                    $"Available schema version(s): [{string.Join(", ", AvailableSchemaVersions)}].");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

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
                                Path = childEl.Attribute("path")?.Value ?? "",
                                FrameworkVersion = childEl.Attribute("frameworkVersion")?.Value ?? ""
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
                    else if (childEl.Name.LocalName == "Configuration")
                    {
                        currentSol.Configurations.Add(ParseConfiguration(childEl));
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

        /// <summary>
        /// Parses a &lt;Configuration name="..."&gt; element, populating its Options
        /// from child elements. Nullable OptionsDefinition members stay null when the
        /// element is absent from the source document, preserving input fidelity
        /// (audit F7 / TASK-007): "not specified" is distinct from an explicit value.
        /// </summary>
        private ConfigurationDefinition ParseConfiguration(XElement confEl)
        {
            var conf = new ConfigurationDefinition
            {
                Name = confEl.Attribute("name")?.Value ?? "",
                // Audit H3 / TASK-012: capture the schema-required platform attribute
                // so .sln configuration keys are derived from the document.
                Platform = confEl.Attribute("platform")?.Value ?? ""
            };

            var optionsEl = confEl.Elements().FirstOrDefault(e => e.Name.LocalName == "Options");
            if (optionsEl != null)
            {
                conf.Options = ParseOptions(optionsEl);
            }

            return conf;
        }

        private OptionsDefinition ParseOptions(XElement optionsEl)
        {
            var opts = new OptionsDefinition();
            foreach (var child in optionsEl.Elements())
            {
                var value = child.Value?.Trim();
                switch (child.Name.LocalName)
                {
                    case "CompilerDefines": opts.CompilerDefines = value; break;
                    case "OptimizeCode": opts.OptimizeCode = value; break;
                    case "AllowUnsafe": opts.AllowUnsafe = value; break;
                    case "OutputPath": opts.OutputPath = value; break;
                    case "DebugInformation": opts.DebugInformation = value; break;
                    case "SuppressWarnings": opts.SuppressWarnings = value; break;
                    case "AppendTargetFrameworkToOutputPath": opts.AppendTargetFrameworkToOutputPath = value; break;
                    case "AppendRuntimeIdentifierToOutputPath": opts.AppendRuntimeIdentifierToOutputPath = value; break;
                    case "CheckUnderflowOverflow": opts.CheckUnderflowOverflow = value; break;
                    case "WarningLevel": opts.WarningLevel = value; break;
                    case "WarningsAsErrors": opts.WarningsAsErrors = value; break;
                    case "IncrementalBuild": opts.IncrementalBuild = value; break;
                    case "NoStdLib": opts.NoStdLib = value; break;
                    case "Prefer32Bit": opts.Prefer32Bit = value; break;
                    case "UseCommonOutputDirectory": opts.UseCommonOutputDirectory = value; break;
                    case "OutputType": opts.OutputType = value; break;
                }
            }
            return opts;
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

            foreach (var confEl in projEl.Elements().Where(e => e.Name.LocalName == "Configuration"))
            {
                proj.Configurations.Add(ParseConfiguration(confEl));
            }

            foreach (var refEl in projEl.Elements().Where(e => e.Name.LocalName == "Reference"))
            {
                var pathAttr = refEl.Attribute("path");
                var refPath = pathAttr?.Value ?? "";

                // Explicit <Variant> child elements: the document controls the
                // variant taxonomy (condition + file passed through verbatim).
                var variants = new List<VariantDefinition>();
                foreach (var variantEl in refEl.Elements().Where(e => e.Name.LocalName == "Variant"))
                {
                    variants.Add(new VariantDefinition
                    {
                        Condition = variantEl.Attribute("condition")?.Value ?? "",
                        File = variantEl.Attribute("file")?.Value ?? ""
                    });
                }

                proj.References.Add(new ReferenceDefinition
                {
                    Name = refEl.Attribute("name")?.Value ?? "",
                    Path = refPath,
                    LocalCopy = refEl.Attribute("localCopy")?.Value ?? "false",
                    PlatformVariants = string.Equals(refEl.Attribute("platformVariants")?.Value?.Trim(),
                        "true", StringComparison.OrdinalIgnoreCase),
                    Variants = variants,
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
                        Link = matchEl.Elements().FirstOrDefault(e => e.Name.LocalName == "Link")?.Value ?? "",
                        CopyToOutput = matchEl.Attribute("copyToOutput")?.Value ?? "Never",
                        PreservePath = matchEl.Attribute("preservePath")?.Value ?? "false",
                        LinkPath = matchEl.Attribute("linkPath")?.Value ?? ""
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
                    Log.Info($"[Parser] Processing glob match: {currentPath}");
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