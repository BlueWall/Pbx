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

        /// <summary>
        /// Set while GeneratePublishProfile emits projects (TASK-018); drives
        /// EmitPublishProfileGroup. Null outside the publish-profile path.
        /// </summary>
        private PublishProfile? _activePublishProfile;

        private const string ProjectTypeId = "{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}";
        public bool DevMode { get; set; } = false;
        public bool StrictMode { get; set; } = false;

        private static readonly string DefaultNoWarn =
            "1591;0162;0168;0219;8981;0612;0618;0414;SYSLIB0011;SYSLIB0014;CA1416;SYSLIB0039";

        public Generator(string rootPath)
        {
            _rootPath = rootPath;
        }

        public void Generate(PrebuildDefinition definition)
        {
            Generate(definition, null);
        }

        public void Generate(PrebuildDefinition definition, string? publishProfileName)
        {
            if (!string.IsNullOrEmpty(publishProfileName))
            {
                // TASK-018: an explicitly requested profile must exist. Silent fall-through
                // to normal generation was a footgun (a typo'd profile name silently
                // produced the wrong output shape instead of failing loudly).
                var profiles = definition.PublishProfiles ?? new List<PublishProfile>();
                var profile = profiles.FirstOrDefault(p => p.Name == publishProfileName);
                if (profile == null)
                {
                    var available = profiles.Count == 0
                        ? "(none defined in document)"
                        : string.Join(", ", profiles.Select(p => p.Name));
                    throw new InvalidOperationException(
                        $"Publish profile '{publishProfileName}' was not found. Available profile(s): {available}");
                }
                GeneratePublishProfile(definition, profile);
                return;
            }

            foreach (var solution in definition.Solutions)
            {
                var solutionDir = Path.Combine(_rootPath, solution.Path);

                var allProjects = solution.Projects;
                foreach (var project in solution.Projects)
                {
                    GenerateProject(solutionDir, project, allProjects, definition, solution);
                }

                GenerateSolution(solutionDir, solution);
            }
        }

        private void GeneratePublishProfile(PrebuildDefinition definition, PublishProfile profile)
        {
            Log.Info($"Generating publish profile: {profile.Name}");

            // TASK-018: self-contained publish requires a RID; warn early with a
            // self-documenting message rather than letting dotnet publish fail opaquely.
            if (profile.SelfContained && string.IsNullOrEmpty(profile.RuntimeIdentifier))
            {
                Log.Info(
                    $"WARNING: publish profile '{profile.Name}' sets selfContained=true without a " +
                    "runtimeIdentifier; dotnet publish requires a RID for self-contained output");
            }

            // Locate the target projects matching the IncludeProject names
            var projectsToInclude = new List<ProjectDefinition>();
            foreach (var includeProject in profile.IncludeProjects)
            {
                var project = definition.Solutions.SelectMany(s => s.Projects)
                    .FirstOrDefault(p => p.Name == includeProject.Name);
                if (project != null)
                {
                    projectsToInclude.Add(project);
                }
                else
                {
                    Log.Info(
                        $"WARNING: Project '{includeProject.Name}' not found for publish profile '{profile.Name}'");
                }
            }

            // Generate each project with publishing properties. _activePublishProfile
            // routes EmitPublishProfileGroup for exactly these projects (TASK-018).
            _activePublishProfile = profile;
            try
            {
                foreach (var project in projectsToInclude)
                {
                    var solution = definition.Solutions.FirstOrDefault(s => s.Projects.Contains(project));
                    if (solution != null)
                    {
                        var solutionDir = Path.Combine(_rootPath, solution.Path);
                        var allProjects = solution.Projects;
                        GenerateProject(solutionDir, project, allProjects, definition, solution);
                    }
                }
            }
            finally
            {
                _activePublishProfile = null;
            }
        }

        /// <summary>
        /// Emits the active publish profile's SDK-style properties (TASK-018) into every
        /// included project. Emission policy mirrors the options pipeline: only declared,
        /// non-default values are emitted (absence stays absent). When the profile declares
        /// a `configuration` attribute, the group is conditioned on it so profile properties
        /// never leak into other configurations. Post-publish output shaping (excludeGlobs,
        /// ConfigAnchor) is applied by the CLI publish step (PublishPostProcessor).
        /// </summary>
        private void EmitPublishProfileGroup(ProjectRootElement root)
        {
            var profile = _activePublishProfile;
            if (profile == null) return;

            var emits = new List<KeyValuePair<string, string>>();
            if (profile.SelfContained) emits.Add(new KeyValuePair<string, string>("SelfContained", "true"));
            if (!string.IsNullOrEmpty(profile.RuntimeIdentifier)) emits.Add(new KeyValuePair<string, string>("RuntimeIdentifier", profile.RuntimeIdentifier));
            if (profile.SingleFile) emits.Add(new KeyValuePair<string, string>("PublishSingleFile", "true"));
            if (profile.TrimBinaries) emits.Add(new KeyValuePair<string, string>("PublishTrimmed", "true"));
            if (emits.Count == 0) return;

            var group = root.AddPropertyGroup();
            if (!string.IsNullOrEmpty(profile.Configuration))
            {
                group.Condition = $"'$(Configuration)' == '{profile.Configuration}'";
            }
            foreach (var emit in emits)
            {
                group.AddProperty(emit.Key, emit.Value);
            }
        }

        /// <summary>
        /// Emits configuration-conditional PropertyGroups honoring the prebuild
        /// &lt;Options&gt; elements (audit F7 / TASK-007). Resolution is per option:
        /// project-level values override solution-level values; options absent from
        /// the source document stay unset so SDK/MSBuild defaults apply. OutputPath
        /// is honored per decision-004 (option a): document-declared values emit
        /// here and override the main-group bin/ default. Legacy options with no
        /// SDK-style equivalent (NoStdLib, IncrementalBuild, Prefer32Bit,
        /// UseCommonOutputDirectory) are surfaced as parser warnings rather than
        /// silently dropped.
        /// </summary>
        private void EmitConfigurationOptionGroups(ProjectRootElement root, SolutionDefinition? solution, ProjectDefinition projectDef)
        {
            var configNames = new List<string>();
            void AddNames(List<ConfigurationDefinition> configs)
            {
                foreach (var c in configs)
                    if (!configNames.Contains(c.Name))
                        configNames.Add(c.Name);
            }
            if (solution != null) AddNames(solution.Configurations);
            AddNames(projectDef.Configurations);

            foreach (var name in configNames)
            {
                var solOpts = solution?.Configurations.FirstOrDefault(c => c.Name == name)?.Options;
                var projOpts = projectDef.Configurations.FirstOrDefault(c => c.Name == name)?.Options;

                var group = root.AddPropertyGroup();
                group.Condition = $"'$(Configuration)' == '{name}'";

                EmitOption(group, "AllowUnsafeBlocks", Resolve(projOpts?.AllowUnsafe, solOpts?.AllowUnsafe));
                EmitOption(group, "Optimize", Resolve(projOpts?.OptimizeCode, solOpts?.OptimizeCode));
                EmitOption(group, "CheckForOverflowUnderflow", Resolve(projOpts?.CheckUnderflowOverflow, solOpts?.CheckUnderflowOverflow));
                EmitOption(group, "WarningLevel", Resolve(projOpts?.WarningLevel, solOpts?.WarningLevel));
                EmitOption(group, "AppendTargetFrameworkToOutputPath", Resolve(projOpts?.AppendTargetFrameworkToOutputPath, solOpts?.AppendTargetFrameworkToOutputPath));
                EmitOption(group, "AppendRuntimeIdentifierToOutputPath", Resolve(projOpts?.AppendRuntimeIdentifierToOutputPath, solOpts?.AppendRuntimeIdentifierToOutputPath));

                // decision-004 (option a): document-declared OutputPath is honored.
                // OutDir is the effective output-directory property in SDK-style
                // projects (Microsoft.Common.CurrentVersion.targets folds OutputPath
                // into OutDir only when OutDir is empty, and the main group presets
                // OutDir=bin/), so mirror the document value into both properties or
                // the main-group OutDir wins and the layout stays per-project.
                var documentOutputPath = Resolve(projOpts?.OutputPath, solOpts?.OutputPath);
                EmitOption(group, "OutputPath", documentOutputPath);
                EmitOption(group, "OutDir", documentOutputPath);

                // Audit H2 / TASK-011: document Options/OutputType is honored per
                // configuration. Invalid values warn and fall back to the main-group
                // value derived from Project@type.
                EmitOption(group, "OutputType", NormalizeOutputType(Resolve(projOpts?.OutputType, solOpts?.OutputType)));

                // LangVersion: document-driven C# language version override. OpenSim
                // test sources bind the classic NUnit API through the legacy shim, a
                // binding path only the C# 14 compiler resolves; without this the
                // net8.0 default (C# 12) fails those call sites with CS9202.
                EmitOption(group, "LangVersion", Resolve(projOpts?.LangVersion, solOpts?.LangVersion));

                // WarningsAsErrors: StrictMode is an explicit Pbx policy flag and always wins.
                if (!StrictMode)
                {
                    EmitOption(group, "TreatWarningsAsErrors", Resolve(projOpts?.WarningsAsErrors, solOpts?.WarningsAsErrors));
                }

                // SuppressWarnings unions with the generator's DefaultNoWarn baseline.
                var suppressed = Resolve(projOpts?.SuppressWarnings, solOpts?.SuppressWarnings);
                if (!DevMode && !string.IsNullOrWhiteSpace(suppressed))
                {
                    var merged = DefaultNoWarn.Split(';')
                        .Concat(suppressed.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                        .Select(s => s.Trim())
                        .Where(s => s.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    group.AddProperty("NoWarn", string.Join(";", merged));
                }

                // CompilerDefines appends to (rather than replaces) any constants defined elsewhere.
                var defines = Resolve(projOpts?.CompilerDefines, solOpts?.CompilerDefines);
                if (!string.IsNullOrWhiteSpace(defines))
                {
                    group.AddProperty("DefineConstants", $"$(DefineConstants);{defines.Trim()}");
                }

                // DebugInformation: legacy full debug symbols map to portable PDBs; false removes them.
                var debugInfo = Resolve(projOpts?.DebugInformation, solOpts?.DebugInformation);
                if (!string.IsNullOrWhiteSpace(debugInfo))
                {
                    group.AddProperty("DebugType", IsLegacyTrue(debugInfo) ? "portable" : "none");
                }

                // Schema 1.21 / TASK-026: modeled legacy build-event and documentation
                // options. SDK-style MSBuild honors the PreBuildEvent/PostBuildEvent
                // properties verbatim (verified); GenerateDocumentationFile /
                // DocumentationFile / SignAssembly + AssemblyOriginatorKeyFile are the
                // direct SDK-style equivalents of the legacy options.
                EmitOption(group, "PreBuildEvent", Resolve(projOpts?.PreBuildEvent, solOpts?.PreBuildEvent));
                EmitOption(group, "PostBuildEvent", Resolve(projOpts?.PostBuildEvent, solOpts?.PostBuildEvent));
                var generateDocumentation = Resolve(projOpts?.GenerateDocumentation, solOpts?.GenerateDocumentation);
                if (!string.IsNullOrWhiteSpace(generateDocumentation))
                {
                    EmitOption(group, "GenerateDocumentationFile", IsLegacyTrue(generateDocumentation) ? "true" : "false");
                }
                EmitOption(group, "DocumentationFile", Resolve(projOpts?.XmlDocFile, solOpts?.XmlDocFile));
                var keyFile = Resolve(projOpts?.KeyFile, solOpts?.KeyFile);
                if (!string.IsNullOrWhiteSpace(keyFile))
                {
                    EmitOption(group, "SignAssembly", "true");
                    EmitOption(group, "AssemblyOriginatorKeyFile", keyFile);
                }
            }
        }

        /// <summary>
        /// Resolves a single option: project-level value wins when present, otherwise
        /// solution-level; blank/absent resolves to null (unset).
        /// </summary>
        private static string? Resolve(string? projectValue, string? solutionValue)
        {
            var value = projectValue ?? solutionValue;
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private static bool IsLegacyTrue(string value) =>
            string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Normalizes a Match@os token to the canonical engine vocabulary
        /// (windows / linux / osx). Aliases: win->windows, unix->linux,
        /// macos/darwin->osx. Returns null for unknown tokens so the caller
        /// can warn instead of silently dropping the OS constraint.
        /// </summary>
        private static string? NormalizeOsToken(string raw)
        {
            switch (raw.Trim().ToLowerInvariant())
            {
                case "windows":
                case "win":
                    return "windows";
                case "linux":
                case "unix":
                    return "linux";
                case "osx":
                case "macos":
                case "darwin":
                    return "osx";
                default:
                    return null;
            }
        }

        private static void EmitOption(ProjectPropertyGroupElement group, string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                group.AddProperty(name, value);
            }
        }

        // Audit H1 / TASK-010: TargetFramework is derived from the document's
        // frameworkVersion token (legacy underscore form, e.g. net8_0 -> net8.0).
        // Missing or structurally invalid values warn once and fall back to the
        // default moniker; there is no hardcoded TFM in the emission path.
        private const string DefaultTargetFramework = "net8.0";
        private bool _frameworkVersionWarned = false;

        private string MapTargetFramework(string? frameworkVersion)
        {
            var value = (frameworkVersion ?? "").Trim();
            if (value.Length == 0)
            {
                WarnFrameworkVersion("frameworkVersion is not declared on <Solution>");
                return DefaultTargetFramework;
            }
            var moniker = value.Replace('_', '.');
            if (!Regex.IsMatch(moniker, @"^[A-Za-z][A-Za-z0-9]*(\.[0-9A-Za-z]+)+$"))
            {
                WarnFrameworkVersion($"frameworkVersion '{value}' is not a recognizable target framework moniker");
                return DefaultTargetFramework;
            }
            return moniker;
        }

        private void WarnFrameworkVersion(string reason)
        {
            if (_frameworkVersionWarned) return;
            _frameworkVersionWarned = true;
            Log.Info($"WARNING: {reason}; falling back to TargetFramework '{DefaultTargetFramework}'.");
        }

        // Audit H2 / TASK-011: normalize a document-declared OutputType option to
        // its canonical MSBuild spelling. Recognized values are case-insensitive;
        // unrecognized values warn and return null so the main-group value (derived
        // from Project@type) stands - an invalid option never silently rewrites output.
        private static readonly string[] KnownOutputTypes = { "Exe", "WinExe", "Library", "Module" };

        private static string? NormalizeOutputType(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var trimmed = value.Trim();
            // Project@type="Test" is document vocabulary, not an MSBuild OutputType:
            // test projects compile as libraries (dotnet test drives them via the
            // Test SDK). Map it instead of warning so reverse-engineered documents
            // and forward generation agree without noise.
            if (string.Equals(trimmed, "Test", StringComparison.OrdinalIgnoreCase))
            {
                return "Library";
            }
            foreach (var known in KnownOutputTypes)
            {
                if (string.Equals(trimmed, known, StringComparison.OrdinalIgnoreCase))
                    return known;
            }
            Log.Info($"WARNING: Options/OutputType value '{trimmed}' is not a recognized MSBuild OutputType (Exe, WinExe, Library, Module); ignoring it.");
            return null;
        }

        private void GenerateSolution(string solutionDir, SolutionDefinition solution)
        {
            var slnPath = Path.Combine(solutionDir, $"{solution.Name}.sln");
            Log.Info($"  -> Generating solution: {solution.Name}.sln");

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

            // Audit H3 / TASK-012: solution configurations are derived from the
            // document's Configuration set (union of solution-level and every
            // project's configurations), never hardcoded.
            var solutionConfigs = CollectSolutionConfigurations(solution);

            sb.AppendLine("Global");
            sb.AppendLine("	GlobalSection(SolutionConfigurationPlatforms) = preSolution");
            foreach (var (configName, configPlatform) in solutionConfigs)
                sb.AppendLine($"		{configName}|{configPlatform} = {configName}|{configPlatform}");
            sb.AppendLine("	EndGlobalSection");
            sb.AppendLine("	GlobalSection(ProjectConfigurationPlatforms) = postSolution");

            foreach (var project in solution.Projects)
            {
                var guid = GuidFromName(project.Name);
                foreach (var (configName, configPlatform) in solutionConfigs)
                {
                    sb.AppendLine($"		{{{guid}}}.{configName}|{configPlatform}.ActiveCfg = {configName}|{configPlatform}");
                    sb.AppendLine($"		{{{guid}}}.{configName}|{configPlatform}.Build.0 = {configName}|{configPlatform}");
                }
            }

            sb.AppendLine("	EndGlobalSection");
            sb.AppendLine("	GlobalSection(SolutionProperties) = preSolution");
            sb.AppendLine("		HideSolutionNode = FALSE");
            sb.AppendLine("	EndGlobalSection");
            sb.AppendLine("EndGlobal");

            File.WriteAllText(slnPath, sb.ToString());
            Log.Info($"     Done. -> {slnPath}");
        }

        // Audit H3 / TASK-012: derive the .sln configuration set from the document:
        // the union of solution-level and all project-level <Configuration> elements,
        // in first-seen order. Blank platforms default to "Any CPU". A degenerate
        // document with no configurations at all falls back to the legacy pair.
        private static List<(string Name, string Platform)> CollectSolutionConfigurations(SolutionDefinition solution)
        {
            var pairs = new List<(string Name, string Platform)>();
            void Add(string? name, string? platform)
            {
                if (string.IsNullOrWhiteSpace(name)) return;
                var plat = string.IsNullOrWhiteSpace(platform) ? "Any CPU" : platform.Trim();
                var pair = (name.Trim(), plat);
                if (!pairs.Contains(pair)) pairs.Add(pair);
            }
            foreach (var c in solution.Configurations) Add(c.Name, c.Platform);
            foreach (var p in solution.Projects)
                foreach (var c in p.Configurations) Add(c.Name, c.Platform);
            if (pairs.Count == 0)
            {
                Add("Debug", "Any CPU");
                Add("Release", "Any CPU");
            }
            return pairs;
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
                Log.Info($"  Removing: {file}");
                File.Delete(file);
            }

            var slnFiles = Directory.GetFiles(rootPath, "*.sln", SearchOption.AllDirectories);
            foreach (var file in slnFiles)
            {
                Log.Info($"  Removing: {file}");
                File.Delete(file);
            }
        }

        private void GenerateProject(string solutionDir, ProjectDefinition projectDef,
            List<ProjectDefinition> allProjects, PrebuildDefinition definition, SolutionDefinition? solution)
        {
            try
            {
                string pDefPath = projectDef.Path ?? "";
                string pDefName = projectDef.Name ?? "";

                var projectPath = Path.Combine(solutionDir, pDefPath);
                var projectFile = Path.Combine(projectPath, $"{pDefName}.csproj");

                if (string.IsNullOrEmpty(pDefName))
                {
                    Log.Info($"[ERROR] Found a project with NO NAME in solution directory '{solutionDir}'.");
                    return;
                }

                Log.Info($"  -> Generating project: {pDefName} (Path: {pDefPath})");

                var root = ProjectRootElement.Create();
                root.Sdk = "Microsoft.NET.Sdk";
                root.ToolsVersion = "";

                var mainGroup = root.AddPropertyGroup();
                mainGroup.AddProperty("TargetFramework", MapTargetFramework(solution?.FrameworkVersion));
                mainGroup.AddProperty("OutputType",
                    projectDef.Type == "Exe" || projectDef.Type == "WinExe" ? "Exe" : "Library");
                mainGroup.AddProperty("ImplicitUsings", "disable");
                mainGroup.AddProperty("AllowUnsafeBlocks", "True");
                mainGroup.AddProperty("AppendTargetFrameworkToOutputPath", "false");
                mainGroup.AddProperty("AppendRuntimeIdentifierToOutputPath", "false");
                mainGroup.AddProperty("EnableDefaultCompileItems", "true");
                mainGroup.AddProperty("GenerateAssemblyInfo", "false");
                // Legacy classic csproj defaulted Deterministic=false; the SDK flips it
                // to true, which rejects wildcard AssemblyVersion strings (CS8357) found
                // in OpenSim sources (e.g. "0.7.6.*" in Properties/AssemblyInfo.cs).
                // Mirror the legacy default so wildcard versions compile.
                mainGroup.AddProperty("Deterministic", "false");
                mainGroup.AddProperty("EnableUnsafeBinaryFormatterSerialization", "true");
                mainGroup.AddProperty("CopyLocalLockFileAssemblies", "true");
                mainGroup.AddProperty("PublishDir", "bin/");
                mainGroup.AddProperty("OutDir", "bin/");
                mainGroup.AddProperty("OutputPath", "bin/");

                if (!DevMode)
                {
                    mainGroup.AddProperty("NoWarn", DefaultNoWarn);
                }

                if (StrictMode)
                {
                    mainGroup.AddProperty("TreatWarningsAsErrors", "true");
                }

                EmitConfigurationOptionGroups(root, solution, projectDef);
                EmitPublishProfileGroup(root);

                var platformVariantTarget = ProcessReferences(root, solutionDir, projectDef, allProjects, definition);
                ProcessFiles(root, solutionDir, projectPath, pDefPath, projectDef.Files, allProjects, projectDef.Type);
                ProcessAssets(root, projectDef.Assets);


                root.Save(projectFile);

                var xml = File.ReadAllText(projectFile);
                var regex = new Regex(@"<Project\b[^>]*>");
                xml = regex.Replace(xml, "<Project Sdk=\"Microsoft.NET.Sdk\">", 1);
                xml = Regex.Replace(xml, "\\s*Include=\"\"", "");
                if (!string.IsNullOrEmpty(platformVariantTarget))
                {
                    // Inject the platform-variant runtime copy target before the close.
                    xml = xml.Replace("</Project>", platformVariantTarget + "\n</Project>");
                }
                File.WriteAllText(projectFile, xml, Encoding.UTF8);

                Log.Info($"     Done. -> {projectFile}");
            }
            catch (Exception ex)
            {
                Log.Info($"FATAL ERROR in Project '{projectDef.Name}' (Path: '{projectDef.Path}')");
                Log.Info($"     Trace Info: solutionDir='{solutionDir}'");
                Log.Info($"     Exception Details: {ex.GetType().Name}: {ex.Message}");
                throw;
            }
        }

        private void ProcessFiles(ProjectRootElement root, string solutionDir, string projectPath,
            string projectRelPath, List<MatchDefinition> matches, List<ProjectDefinition> allProjects,
            string projectType)
        {
            // TASK-2: a type="Test" project is meant to compile its own tree — the OpenSim
            // "duplicate assembly with tests added in" pattern (see the Capabilities.Handlers.Tests
            // comment in prebuild.xml). The base Tests/** mask and the sibling-sub-project
            // excludes below are Library-project safeguards; applied to a test project they strip
            // exactly the Tests/ subdirs it owns, so both are suppressed for test projects.
            bool isTestProject = string.Equals(projectType?.Trim(), "Test", StringComparison.OrdinalIgnoreCase);

            // 1. Compute Compile Remove: exclude standard dirs + any sibling sub-project directories
            //    so their .cs files don't get double-compiled into this project's assembly.
            var absProjectPath = Path.GetFullPath(projectPath);
            var siblingExcludes = isTestProject ? new List<string>() : allProjects
                .Where(p => p.Path != null && p.Path != projectRelPath)
                .Select(p => Path.GetFullPath(Path.Combine(solutionDir, p.Path!)))
                .Where(sibPath => sibPath.StartsWith(absProjectPath + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                .Select(sibPath =>
                {
                    var rel = Path.GetRelativePath(projectPath, sibPath).Replace("\\", "/");
                    return $"{rel}/**";
                })
                .ToList();

            // AssemblyInfo.cs files must stay compiled: they carry assembly-level
            // attributes (e.g. OpenSim's [assembly: AddinRoot("OpenSim.Region.Framework")]).
            // Legacy Prebuild compiles them via default SDK globbing (VSGenericTarget leaves
            // EnableDefaultCompileItems enabled); excluding them here diverged from that
            // behavior and dropped add-in registrations (TASK-029). Documents may still
            // exclude them explicitly via Match/Exclude, which merge into this list below.
            // TASK-2: for type="Test" projects the Tests/** masks are suppressed — a test
            // project exists to compile the Tests/ trees it owns. Library projects keep the
            // masks so sibling test code is never pulled into their assembly.
            // TASK-2 (CS0579): type="Test" projects additionally mask **/AssemblyInfo.cs.
            // Whole-tree compilation of a test project sweeps in every AssemblyInfo.cs beneath
            // its path (OpenSim's ScriptEngine tree alone has three); each declares the same
            // assembly-level attributes, producing CS0579 "duplicate attribute" errors. Test
            // assemblies are not add-ins — they are never LoadPlugin-discovered — so they need
            // no AddinRoot/Addin attributes. Library projects keep them compiled (TASK-029).
            var baseRemove = isTestProject
                ? "bin/**;obj/**;**/obj/**;**/AssemblyInfo.cs"
                : "Tests/**;**/Tests/**;bin/**;obj/**;**/obj/**";
            var removeValue = siblingExcludes.Count > 0
                ? baseRemove + ";" + string.Join(";", siblingExcludes)
                : baseRemove;

            // TASK-008: <Exclude> children of <Match> elements are honored, not inert.
            // Semantics: each exclude pattern is an MSBuild-style glob scoped to the
            // owning Match's path; a bare name (no wildcards) excludes both the entry
            // itself and everything beneath it. Compile-type excludes merge into the
            // project's Compile Remove list (deduped); other build actions get their
            // own <ItemType Remove="..."> group so no declared exclusion is dropped.
            var docCompileExcludes = new List<string>();
            var docOtherExcludes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (matches != null)
            {
                foreach (var match in matches)
                {
                    if (match.Excludes == null || match.Excludes.Count == 0) continue;
                    var matchPath = string.IsNullOrEmpty(match.Path) ? "." : match.Path;
                    var itemType = string.IsNullOrEmpty(match.BuildAction) ? "Compile" : match.BuildAction;
                    foreach (var exclude in match.Excludes)
                    {
                        foreach (var glob in TranslateExcludeGlob(matchPath, exclude.Pattern))
                        {
                            if (string.Equals(itemType, "Compile", StringComparison.OrdinalIgnoreCase))
                            {
                                docCompileExcludes.Add(glob);
                            }
                            else
                            {
                                if (!docOtherExcludes.TryGetValue(itemType, out var excludeList))
                                {
                                    excludeList = new List<string>();
                                    docOtherExcludes[itemType] = excludeList;
                                }
                                excludeList.Add(glob);
                            }
                        }
                    }
                }
            }

            if (docCompileExcludes.Count > 0)
            {
                var seen = new HashSet<string>(removeValue.Split(';'), StringComparer.OrdinalIgnoreCase);
                var extras = new List<string>();
                foreach (var glob in docCompileExcludes)
                {
                    if (seen.Add(glob)) extras.Add(glob);
                }
                if (extras.Count > 0)
                {
                    removeValue = removeValue + ";" + string.Join(";", extras);
                }
            }

            var compileRemoveGroup = root.AddItemGroup();
            var compileItem = root.CreateItemElement("Compile");
            compileItem.Remove = removeValue;
            compileRemoveGroup.AppendChild(compileItem);

            if (matches == null || matches.Count == 0) return;

            ProjectItemGroupElement? defaultGroup = null;
            Dictionary<string, ProjectItemGroupElement> osGroups = new Dictionary<string, ProjectItemGroupElement>();

            foreach (var match in matches)
            {
                string matchPath = string.IsNullOrEmpty(match.Path) ? "." : match.Path;

                if (IsIgnored(matchPath))
                {
                    Log.Info($"WARNING: Match node targets ignored directory '{matchPath}'. Skipping.");
                    continue;
                }

                var itemType = string.IsNullOrEmpty(match.BuildAction) ? "Compile" : match.BuildAction;

                // TASK-009: copy semantics. Every declared attribute is honored
                // or explicitly warned; nothing is silently dropped.
                var copyToOutput = NormalizeCopyToOutput(match.CopyToOutput);
                bool copyActive = copyToOutput.Equals("Always", StringComparison.OrdinalIgnoreCase)
                                  || copyToOutput.Equals("PreserveNewest", StringComparison.OrdinalIgnoreCase);
                bool preservePath = NormalizeBoolFlag(match.PreservePath, "preservePath");
                var linkPath = (match.LinkPath ?? "").Trim().Trim('\\', '/');
                bool copyInert = itemType.Equals("Compile", StringComparison.OrdinalIgnoreCase)
                                 || itemType.Equals("EmbeddedResource", StringComparison.OrdinalIgnoreCase);
                if ((copyActive || preservePath || linkPath.Length > 0) && copyInert)
                {
                    Log.Info(
                        $"WARNING: copy semantics (copyToOutput/preservePath/linkPath) have no effect for build action '{itemType}'; ignoring.");
                    copyActive = false;
                    preservePath = false;
                    linkPath = "";
                }
                else if ((preservePath || linkPath.Length > 0) && !copyActive)
                {
                    Log.Info(
                        "WARNING: preservePath/linkPath require copyToOutput='Always' or 'PreserveNewest' to have an effect; ignoring.");
                }

                // Rule 2: EmbeddedResource wildcard pattern
                if (itemType == "EmbeddedResource")
                {
                    var recurse = match.Recurse.Equals("true", StringComparison.OrdinalIgnoreCase);
                    var wildcardPattern = string.IsNullOrEmpty(match.Path) ? "" : match.Path;
                    if (recurse)
                    {
                        wildcardPattern = string.IsNullOrEmpty(wildcardPattern)
                            ? "**/" + match.Pattern
                            : Path.Combine(wildcardPattern, "**/" + match.Pattern);
                    }
                    else
                    {
                        wildcardPattern = string.IsNullOrEmpty(wildcardPattern)
                            ? match.Pattern
                            : Path.Combine(wildcardPattern, match.Pattern);
                    }

                    wildcardPattern = wildcardPattern.Replace("\\", "/");

                    ProjectItemGroupElement? resourceGroup = null;
                    if (!string.IsNullOrEmpty(match.OS))
                    {
                        var os = NormalizeOsToken(match.OS);
                        if (os == null)
                        {
                            Log.Warn($"WARNING: Match@os='{match.OS}' is not a recognized OS token " +
                                "(windows/win, linux/unix, osx/macos/darwin); its item group will be unconditional.");
                            os = "";
                        }
                        if (!osGroups.TryGetValue(os, out resourceGroup))
                        {
                            var newGroup = root.AddItemGroup();
                            if (newGroup == null)
                            {
                                // Fallback to default group if we can't create a new group
                                if (defaultGroup == null)
                                {
                                    defaultGroup = root.AddItemGroup();
                                }

                                resourceGroup = defaultGroup;
                            }
                            else
                            {
                                resourceGroup = newGroup;
                                switch (os)
                                {
                                    case "windows":
                                        resourceGroup.Condition = "$([MSBuild]::IsOSPlatform('Windows'))";
                                        break;
                                    case "linux":
                                        resourceGroup.Condition = "$([MSBuild]::IsOSPlatform('Linux'))";
                                        break;
                                    case "osx":
                                        resourceGroup.Condition = "$([MSBuild]::IsOSPlatform('OSX'))";
                                        break;
                                }

                                osGroups[os] = resourceGroup;
                            }
                        }
                    }
                    else
                    {
                        if (defaultGroup == null)
                        {
                            defaultGroup = root.AddItemGroup();
                        }

                        resourceGroup = defaultGroup;
                    }

                    if (resourceGroup != null)
                    {
                        resourceGroup.AddItem("EmbeddedResource", wildcardPattern);
                    }

                    continue;
                }

                // If it's a compile item, we only add it if it's special (has OS or Link)
                bool isCompile = itemType == "Compile";
                bool isStandardCompile =
                    isCompile && string.IsNullOrEmpty(match.OS) && string.IsNullOrEmpty(match.Link);

                bool isCrossBoundary = matchPath.StartsWith("..", StringComparison.Ordinal)
                                       || matchPath.Replace('\\', '/').StartsWith("../", StringComparison.Ordinal);

                if (isStandardCompile && !isCrossBoundary)
                {
                    // Skip: implicit SDK compilation handles in-tree standard .cs files
                    continue;
                }

                // Otherwise, add the item explicitly to preserve custom build actions, OS constraints, or Links
                ProjectItemGroupElement? currentGroup = null;
                if (!string.IsNullOrEmpty(match.OS))
                {
                    var os = NormalizeOsToken(match.OS);
                    if (os == null)
                    {
                        Log.Warn($"WARNING: Match@os='{match.OS}' is not a recognized OS token " +
                            "(windows/win, linux/unix, osx/macos/darwin); its item group will be unconditional.");
                        os = "";
                    }
                    if (!osGroups.TryGetValue(os, out currentGroup))
                    {
                        var newGroup = root.AddItemGroup();
                        if (newGroup == null)
                        {
                            // Fallback to default group if we can't create a new group
                            if (defaultGroup == null)
                            {
                                defaultGroup = root.AddItemGroup();
                            }

                            currentGroup = defaultGroup;
                        }
                        else
                        {
                            currentGroup = newGroup;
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
                }
                else
                {
                    if (defaultGroup == null)
                    {
                        defaultGroup = root.AddItemGroup();
                    }

                    currentGroup = defaultGroup;
                }

                if (currentGroup != null)
                {
                    bool recursePattern = match.Recurse.Equals("true", StringComparison.OrdinalIgnoreCase);
                    var glob = matchPath == "." ? match.Pattern : Path.Combine(matchPath, match.Pattern);

                    if (recursePattern && !match.Pattern.Contains("**"))
                    {
                        glob = matchPath == "."
                            ? $"**/{match.Pattern}"
                            : Path.Combine(matchPath, $"**/{match.Pattern}");
                    }

                    var item = currentGroup.AddItem(itemType, glob.Replace("\\", "/"));

                    if (!string.IsNullOrEmpty(match.Link))
                    {
                        item.AddMetadata("Link", match.Link);
                    }

                    // TASK-009: copy semantics metadata. copyToOutput drives
                    // CopyToOutputDirectory (Link-only items keep the historical
                    // PreserveNewest default); preservePath/linkPath shape the
                    // output location via the RecursiveDir TargetPath idiom.
                    if (copyActive)
                    {
                        item.AddMetadata("CopyToOutputDirectory", copyToOutput);
                    }
                    else if (!string.IsNullOrEmpty(match.Link))
                    {
                        item.AddMetadata("CopyToOutputDirectory", "PreserveNewest");
                    }

                    if (copyActive && (preservePath || linkPath.Length > 0))
                    {
                        var targetPrefix = linkPath.Length > 0 ? linkPath + "/" : "";
                        item.AddMetadata("TargetPath", targetPrefix + "%(RecursiveDir)%(Filename)%(Extension)");
                    }
                }
            }
            // TASK-008: emit <ItemType Remove="..."> groups for document-declared
            // excludes on non-Compile build actions (e.g. EmbeddedResource, Content).
            foreach (var entry in docOtherExcludes)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var parts = new List<string>();
                foreach (var glob in entry.Value)
                {
                    if (seen.Add(glob)) parts.Add(glob);
                }
                var removeGroup = root.AddItemGroup();
                var removeItem = root.CreateItemElement(entry.Key);
                removeItem.Remove = string.Join(";", parts);
                removeGroup.AppendChild(removeItem);
            }
        }

        /// <summary>
        /// TASK-009: normalizes a Match copyToOutput attribute value. Absent means
        /// 'Never' (the XSD default). Invalid values warn and fall back to 'Never'
        /// so declared intent is never silently dropped.
        /// </summary>
        private static string NormalizeCopyToOutput(string? value)
        {
            var v = (value ?? "").Trim();
            if (v.Length == 0) return "Never";
            if (v.Equals("Always", StringComparison.OrdinalIgnoreCase)) return "Always";
            if (v.Equals("PreserveNewest", StringComparison.OrdinalIgnoreCase)) return "PreserveNewest";
            if (v.Equals("Never", StringComparison.OrdinalIgnoreCase)) return "Never";
            Log.Info($"WARNING: Invalid copyToOutput value '{value}' on Match element; treating as 'Never'.");
            return "Never";
        }

        /// <summary>
        /// TASK-009: normalizes a boolean Match attribute; invalid values warn and
        /// fall back to false.
        /// </summary>
        private static bool NormalizeBoolFlag(string? value, string attributeName)
        {
            var v = (value ?? "").Trim();
            if (v.Length == 0) return false;
            if (v.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (v.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            Log.Info($"WARNING: Invalid {attributeName} value '{value}'; treating as 'false'.");
            return false;
        }

        /// <summary>
        /// TASK-008: translates an &lt;Exclude pattern="..."&gt; from a &lt;Match&gt; element
        /// into MSBuild Remove globs. The pattern is scoped to the owning Match's path;
        /// a bare name (no wildcards) excludes both the entry itself and everything
        /// beneath it, since a legacy document cannot distinguish file from directory.
        /// </summary>
        private static IEnumerable<string> TranslateExcludeGlob(string matchPath, string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern)) yield break;

            var normalized = pattern.Replace('\\', '/').Trim();
            while (normalized.StartsWith("./", StringComparison.Ordinal))
            {
                normalized = normalized.Substring(2);
            }

            var rel = string.IsNullOrEmpty(matchPath) || matchPath == "."
                ? ""
                : matchPath.Replace('\\', '/').Trim('/') + "/";

            if (normalized.Contains('*') || normalized.Contains('?'))
            {
                yield return rel + normalized;
            }
            else
            {
                yield return rel + normalized;
                yield return rel + normalized + "/**";
            }
        }

        private string ProcessReferences(ProjectRootElement root, string solutionDir, ProjectDefinition projectDef,
            List<ProjectDefinition> allProjects, PrebuildDefinition definition)
        {
            // Accumulates (refName, variantDir, variants) for platform-variant
            // references so a runtime copy target can be emitted (see
            // BuildPlatformVariantTargetXml).
            var variantCopies = new List<(string RefName, string Dir, List<(string Condition, string File)> Variants)>();

            // Audit H5 / TASK-014: test-project detection keys off document data
            // only (Project@type="Test", now schema-enumerated). The legacy
            // name-substring heuristic was a Pbx invention with false positives
            // (any name containing 'test', e.g. "Greatest") and no legacy
            // Prebuild.exe equivalent.
            bool isTestProject = string.Equals(projectDef.Type?.Trim(), "Test", StringComparison.OrdinalIgnoreCase);

            // Process PackageReferences from the project definition
            foreach (var pkgRef in projectDef.PackageReferences)
            {
                if (!string.IsNullOrEmpty(pkgRef.Name))
                {
                    var pkgRefItem = root.AddItem("PackageReference", pkgRef.Name);
                    if (!string.IsNullOrEmpty(pkgRef.Version))
                    {
                        pkgRefItem.AddMetadata("Version", pkgRef.Version);
                    }
                }
            }

            // Only return early if there are no references and it's not a test project and there are no package references
            if (projectDef.References.Count == 0 && !isTestProject && projectDef.PackageReferences.Count == 0) return "";

            var itemGroup = root.AddItemGroup();

            foreach (var reference in projectDef.References)
            {
                var refName = reference.Name;
                if (refName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    refName = refName.Substring(0, refName.Length - 4);
                }

                // Avoid duplicates - check for existing items with the same name and type
                bool isDuplicate = root.Items.Any(i =>
                    i.Include.Equals(refName, StringComparison.OrdinalIgnoreCase) &&
                    (i.ItemType == "Reference" || i.ItemType == "ProjectReference" ||
                     i.ItemType == "PackageReference"));

                if (isDuplicate)
                {
                    continue;
                }

                string pDefPath = projectDef.Path ?? "";
                var projDir = Path.Combine(solutionDir, pDefPath);

                // Platform-variant references (e.g. System.Drawing.Common, which
                // OpenSim ships in the common bin as {name}.dll.linux/.win
                // variants): emit OS-conditional reference groups instead of a
                // single plain-name HintPath, so dotnet build needs no external
                // platform cp step. Declared via <Reference platformVariants="true">.
                if (reference.PlatformVariants || reference.Variants.Count > 0)
                {
                    EmitPlatformVariantReference(root, reference, refName, projDir, projectDef.ReferencePaths, variantCopies);
                    continue;
                }

                var targetProject = allProjects.FirstOrDefault(p => p.Name == refName || p.Name == reference.Name);
                if (targetProject != null)
                {
                    try
                    {
                        string tProjPath = targetProject.Path ?? "";
                        string tProjName = targetProject.Name ?? "";

                        var refPath = Path.Combine(solutionDir, tProjPath, $"{tProjName}.csproj");

                        if (!string.IsNullOrEmpty(projDir) && !string.IsNullOrEmpty(refPath))
                        {
                            var relativePath = Path.GetRelativePath(projDir, refPath);
                            itemGroup.AddItem("ProjectReference", relativePath.Replace("\\", "/"));
                        }
                    }
                    catch (Exception)
                    {
                        Log.Info(
                            $"[FATAL-REF] Error while processing reference '{reference.Name}' in project '{projectDef.Name}'");
                        throw;
                    }

                    continue;
                }

                if (!reference.HasPath)
                {
                    // Try to resolve via ReferencePaths if path is empty
                    string resolvedPath = "";
                    var dllFile = reference.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        ? reference.Name
                        : $"{reference.Name}.dll";

                    foreach (var refPath in projectDef.ReferencePaths)
                    {
                        // Anchor Synchronization: refPath is interpreted relative to projDir
                        var fullRefPath = Path.GetFullPath(Path.Combine(projDir, refPath));
                        var potentialPath = Path.Combine(fullRefPath, dllFile);
                        if (File.Exists(potentialPath))
                        {
                            resolvedPath = fullRefPath;
                            break;
                        }
                    }

                    if (string.IsNullOrEmpty(resolvedPath))
                    {
                        // No path attribute and not found in ReferencePaths
                        bool isSystem = refName.StartsWith("System") || refName == "Microsoft.CSharp" ||
                                        refName == "mscorlib" || refName == "netstandard";
                        if (!isSystem || refName.Contains("Drawing") || refName.Contains("Configuration"))
                        {
                            // Assume bin
                            var refItem = itemGroup.AddItem("Reference", refName);
                            var rootBin = Path.GetFullPath(Path.Combine(_rootPath, "bin"));
                            var relativeBin = Path.GetRelativePath(projDir, rootBin).Replace("\\", "/");
                            if (!relativeBin.EndsWith("/")) relativeBin += "/";

                            string hintPath = $"{relativeBin}{dllFile}";
                            refItem.AddMetadata("HintPath", hintPath);
                        }
                        else
                        {
                            var refItem = itemGroup.AddItem("PackageReference", refName);
                            if (refName.Equals("Nini", StringComparison.OrdinalIgnoreCase) ||
                                refName.Equals("SlipStream.Addins", StringComparison.OrdinalIgnoreCase))
                            {
                                refItem.AddMetadata("Private", "False");
                            }
                        }
                    }
                    else
                    {
                        // Found in ReferencePaths -> Local Reference
                        var refItem = itemGroup.AddItem("Reference", refName);
                        var fullHintPath = Path.Combine(resolvedPath, dllFile);
                        var relativeHintPath = Path.GetRelativePath(projDir, fullHintPath).Replace("\\", "/");
                        refItem.AddMetadata("HintPath", relativeHintPath);
                        refItem.AddMetadata("ExcludeAssets", "runtime");
                    }
                }
                else
                {
                    // Has path attribute -> synthesize as <Reference> with <HintPath>
                    var refItem = itemGroup.AddItem("Reference", refName);

                    // Anchor Synchronization: reference.Path is interpreted relative to projDir
                    string pathStr = reference.Path.Replace("\\", "/");
                    if (!pathStr.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                        !pathStr.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!pathStr.EndsWith("/")) pathStr += "/";
                        var dllFile = reference.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                            ? reference.Name
                            : $"{reference.Name}.dll";
                        pathStr += dllFile;
                    }

                    var fullHintPath = Path.GetFullPath(Path.Combine(projDir, pathStr));

                    if (!File.Exists(fullHintPath))
                    {
                        Log.Info($"[WARNING] Reference '{refName}' not found at: {fullHintPath}");
                    }

                    var relativeHintPath = Path.GetRelativePath(projDir, fullHintPath).Replace("\\", "/");
                    refItem.AddMetadata("HintPath", relativeHintPath);
                    refItem.AddMetadata("ExcludeAssets", "runtime");
                }
            }

            // Apply default test fixtures for test projects
            if (isTestProject)
            {
                foreach (var defaultFixture in definition.DefaultTestFixtures)
                {
                    // Check if this package reference is already present in the project
                    bool exists = root.Items.Any(i =>
                        i.ItemType == "PackageReference" &&
                        i.Include.Equals(defaultFixture.Name, StringComparison.OrdinalIgnoreCase));

                    if (!exists)
                    {
                        var pkgRefItem = itemGroup.AddItem("PackageReference", defaultFixture.Name);
                        if (!string.IsNullOrEmpty(defaultFixture.Version))
                        {
                            pkgRefItem.AddMetadata("Version", defaultFixture.Version);
                        }
                    }
                }
            }

            return BuildPlatformVariantTargetXml(variantCopies, Path.Combine(solutionDir, projectDef.Path ?? ""));
        }

        // Shorthand preset for platformVariants="true" documents: mirrors the
        // legacy runprebuild.sh cp step it replaces: "{name}.dll.linux" serves
        // Linux and macOS (legacy treated any non-Windows host as the linux
        // variant); "{name}.dll.win" serves Windows. Documents that declare
        // explicit <Variant> child elements control the taxonomy themselves and
        // never reach this constant.
        private static readonly (string Suffix, string Condition)[] PlatformVariantKinds =
        {
            ("linux", "$([MSBuild]::IsOSPlatform('Linux')) or $([MSBuild]::IsOSPlatform('OSX'))"),
            ("win", "$([MSBuild]::IsOSPlatform('Windows'))")
        };

        // Effective platform variants for a reference: explicit <Variant> child
        // elements win (document-controlled; condition and file are passed through
        // verbatim). The platformVariants="true" shorthand expands to the legacy
        // convention above.
        private static List<(string Condition, string File)> ResolveEffectiveVariants(ReferenceDefinition reference, string refName)
        {
            if (reference.Variants.Count > 0)
            {
                return reference.Variants
                    .Where(v => !string.IsNullOrWhiteSpace(v.File))
                    .Select(v => (v.Condition, v.File))
                    .ToList();
            }
            return PlatformVariantKinds
                .Select(k => (k.Condition, $"{refName}.dll.{k.Suffix}"))
                .ToList();
        }

        private void EmitPlatformVariantReference(ProjectRootElement root, ReferenceDefinition reference,
            string refName, string projDir, List<string> referencePaths,
            List<(string RefName, string Dir, List<(string Condition, string File)> Variants)> variantCopies)
        {
            var variants = ResolveEffectiveVariants(reference, refName);
            string? variantDir = ResolvePlatformVariantDirectory(reference, refName, variants, projDir, referencePaths);
            if (variantDir != null)
            {
                variantCopies.Add((refName, variantDir, variants));
            }

            foreach (var (condition, file) in variants)
            {
                var group = root.AddItemGroup();
                group.Condition = condition;
                var item = group.AddItem("Reference", refName);

                if (variantDir != null)
                {
                    var fullVariantPath = Path.Combine(variantDir, file);
                    if (!File.Exists(fullVariantPath))
                    {
                        Log.Info($"[WARNING] Platform variant '{file}' for reference '{refName}' not found at: {fullVariantPath}");
                    }
                    var relativeHintPath = Path.GetRelativePath(projDir, fullVariantPath).Replace("\\", "/");
                    item.AddMetadata("HintPath", relativeHintPath);
                    item.AddMetadata("ExcludeAssets", "runtime");
                }
            }
        }

        // Resolution order mirrors the regular reference logic: explicit path
        // attribute first, then ReferencePaths, then the solution-root bin.
        // Returns the directory holding the variant files, or null when none was
        // found (the reference is still emitted, conditionally, so the document
        // stays the source of truth).
        private string? ResolvePlatformVariantDirectory(ReferenceDefinition reference, string refName,
            List<(string Condition, string File)> variants, string projDir, List<string> referencePaths)
        {
            bool HasVariants(string dir)
            {
                try
                {
                    return variants.Any(v => File.Exists(Path.Combine(dir, v.File)));
                }
                catch (Exception)
                {
                    return false;
                }
            }

            if (reference.HasPath)
            {
                var pathStr = reference.Path.Replace("\\", "/");
                if (pathStr.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                    pathStr.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    pathStr = Path.GetDirectoryName(pathStr) ?? "";
                }
                var dir = Path.GetFullPath(Path.Combine(projDir, pathStr));
                if (HasVariants(dir)) return dir;
            }

            foreach (var refPath in referencePaths)
            {
                var dir = Path.GetFullPath(Path.Combine(projDir, refPath));
                if (HasVariants(dir)) return dir;
            }

            var rootBin = Path.GetFullPath(Path.Combine(_rootPath, "bin"));
            if (HasVariants(rootBin)) return rootBin;

            return null;
        }

        // Platform-variant references resolve at compile time via OS-conditional
        // ItemGroups, but the runtime probes the plain assembly name in the common
        // bin (the layout the legacy flow produced via its platform cp step). This
        // target — emitted into every csproj that declares platformVariants
        // references — copies the variant file to the plain name after build, so
        // the solution carries its own runtime-placement instruction and no
        // external cp is needed.
        private static string BuildPlatformVariantTargetXml(
            List<(string RefName, string Dir, List<(string Condition, string File)> Variants)> variantCopies, string projDir)
        {
            if (variantCopies.Count == 0) return "";

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var lines = new List<string>();
            foreach (var (refName, dir, variants) in variantCopies)
            {
                if (!seen.Add(refName)) continue;
                foreach (var (condition, file) in variants)
                {
                    var variantFile = Path.Combine(dir, file);
                    if (!File.Exists(variantFile)) continue;
                    var relSource = Path.GetRelativePath(projDir, variantFile).Replace("\\", "/");
                    var relDest = Path.GetRelativePath(projDir, Path.Combine(dir, $"{refName}.dll")).Replace("\\", "/");
                    lines.Add($"    <Copy SourceFiles=\"$(MSBuildProjectDirectory)/{relSource}\" DestinationFiles=\"$(MSBuildProjectDirectory)/{relDest}\" Condition=\"{condition}\" SkipUnchangedFiles=\"true\" />");
                }
            }
            if (lines.Count == 0) return "";

            var sb = new StringBuilder();
            sb.AppendLine("  <Target Name=\"CopyPlatformVariantAssemblies\" AfterTargets=\"Build\">");
            foreach (var line in lines) sb.AppendLine(line);
            sb.AppendLine("  </Target>");
            return sb.ToString();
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

            // SolutionFile.Parse requires a rooted path (MSB0001 otherwise); the
            // CLI hands us whatever the user typed, which may be relative.
            var sln = SolutionFile.Parse(Path.GetFullPath(slnPath));
            var slnDir = Path.GetDirectoryName(Path.GetFullPath(slnPath)) ?? "";

            foreach (var proj in sln.ProjectsInOrder)
            {
                if (proj.ProjectType == SolutionProjectType.SolutionFolder) continue;
                var csprojPath = Path.Combine(slnDir, NormalizeSlnPath(proj.RelativePath));
                SyncToXml(csprojPath, targetXmlPath);
            }

            ReflectSolutionIdentity(sln, slnDir, slnPath, targetXmlPath);
        }

        /// <summary>
        /// .sln files store project paths with Windows separators; on Unix those
        /// backslashes are ordinary characters, so map them to the platform
        /// separator before combining.
        /// </summary>
        private static string NormalizeSlnPath(string relativePath) =>
            relativePath.Replace('\\', Path.DirectorySeparatorChar)
                        .Replace('/', Path.DirectorySeparatorChar);

        /// <summary>
        /// Mirrors solution-level identity from the .sln into the document: the
        /// solution name and the target framework (as the document's
        /// frameworkVersion token, the exact inverse of MapTargetFramework).
        /// Without this, a reverse-engineered document carries no TFM instruction
        /// and forward generation falls back to the default with a warning.
        /// </summary>
        private void ReflectSolutionIdentity(SolutionFile sln, string slnDir, string slnPath, string targetXmlPath)
        {
            var slnName = Path.GetFileNameWithoutExtension(slnPath);

            var tfms = new List<string>();
            foreach (var proj in sln.ProjectsInOrder)
            {
                if (proj.ProjectType == SolutionProjectType.SolutionFolder) continue;
                var csprojPath = Path.Combine(slnDir, NormalizeSlnPath(proj.RelativePath));
                if (!File.Exists(csprojPath)) continue;
                var root = ProjectRootElement.Open(csprojPath);
                var tfm = root.Properties.FirstOrDefault(p => p.Name == "TargetFramework")?.Value?.Trim();
                if (!string.IsNullOrEmpty(tfm) &&
                    !tfms.Contains(tfm, StringComparer.OrdinalIgnoreCase))
                {
                    tfms.Add(tfm);
                }
            }

            string? token = null;
            if (tfms.Count == 1)
            {
                token = tfms[0].Replace('.', '_');
            }
            else if (tfms.Count > 1)
            {
                Log.Info(
                    $"WARNING: solution targets multiple frameworks ({string.Join(", ", tfms)}); frameworkVersion set from '{tfms[0]}'.");
                token = tfms[0].Replace('.', '_');
            }

            var xmlText = File.ReadAllText(targetXmlPath);
            var match = Regex.Match(xmlText, @"<Solution\s[^>]*>");
            if (!match.Success) return;

            var newTag = SetXmlAttribute(match.Value, "name", slnName);
            if (token != null)
            {
                newTag = SetXmlAttribute(newTag, "frameworkVersion", token);
            }

            if (newTag != match.Value)
            {
                xmlText = xmlText.Replace(match.Value, newTag);
                File.WriteAllText(targetXmlPath, xmlText);
                Log.Info($"[Sync] Solution identity: name='{slnName}'" +
                    (token != null ? $" frameworkVersion='{token}'" : ""));
            }
        }

        /// <summary>
        /// Sets (or inserts) an attribute on a single start-tag string.
        /// </summary>
        private static string SetXmlAttribute(string tag, string attribute, string value)
        {
            var pattern = $"{attribute}=\"[^\"]*\"";
            if (Regex.IsMatch(tag, pattern))
            {
                return Regex.Replace(tag, pattern, $"{attribute}=\"{value}\"");
            }
            var close = tag.LastIndexOf('>');
            return tag.Insert(close, $" {attribute}=\"{value}\"");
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
                Log.Info($"[Sync] Adding new project '{projectName}' to XML");
                var projectXml = BuildProjectXml(csprojPath, projectName);

                // Append to the end of the first <Solution> block
                string solPattern = @"(<Solution[^>]*>)(.*?)(</Solution>)";
                var solMatch = Regex.Match(xmlText, solPattern, RegexOptions.Singleline);
                if (solMatch.Success)
                {
                    var updatedSol = solMatch.Groups[1].Value + solMatch.Groups[2].Value + "    " + projectXml + "\n" +
                                     solMatch.Groups[3].Value;
                    xmlText = xmlText.Replace(solMatch.Value, updatedSol);
                }
                else
                {
                    // If no solution exists, we can't easily add it without knowing where. 
                    // But we can try to find <Prebuild> and add a default solution.
                    if (xmlText.Contains("</Prebuild>"))
                    {
                        xmlText = xmlText.Replace("</Prebuild>",
                            $"  <Solution name=\"Default\">\n    {projectXml}\n  </Solution>\n</Prebuild>");
                    }
                }
            }
            else
            {
                var updatedProjectContent = BuildProjectXml(csprojPath, projectName, match.Groups[1].Value);
                xmlText = xmlText.Replace(match.Value, updatedProjectContent);
            }

            File.WriteAllText(targetXmlPath, xmlText);
            Log.Info($"Synced {csprojPath} -> {targetXmlPath}");
        }

        private string BuildProjectXml(string csprojPath, string projectName, string existingInnerContent = "")
        {
            var root = ProjectRootElement.Open(csprojPath);
            var outputPath = root.Properties.FirstOrDefault(p => p.Name == "OutputPath")?.Value ?? "";
            var allowUnsafe = root.Properties.FirstOrDefault(p => p.Name == "AllowUnsafeBlocks")?.Value ?? "";
            var allItems = root.Items.ToList();

            // Reverse-engineer Project@type from project data only (audit H5 principle:
            // the document is the single source of truth, so the reverse mapper must
            // classify faithfully instead of defaulting everything to Library).
            var outputType = (root.Properties.FirstOrDefault(p => p.Name == "OutputType")?.Value ?? "").Trim();
            var isTest =
                allItems.Any(i => i.ItemType == "PackageReference" && i.Include == "Microsoft.NET.Test.Sdk")
                || root.Properties.Any(p => p.Name == "IsTestProject"
                    && string.Equals(p.Value?.Trim(), "true", StringComparison.OrdinalIgnoreCase));
            var projectType = isTest ? "Test"
                : string.Equals(outputType, "WinExe", StringComparison.OrdinalIgnoreCase) ? "WinExe"
                : string.Equals(outputType, "Exe", StringComparison.OrdinalIgnoreCase) ? "Exe"
                : "Library";

            var sb = new StringBuilder();
            sb.AppendLine(
                $"<Project name=\"{projectName}\" path=\"{Path.GetDirectoryName(csprojPath)}\" type=\"{projectType}\">");
            // The XSD requires both name and platform on <Configuration>; a reverse-
            // engineered document must validate against the schema without manual edits.
            sb.AppendLine("      <Configuration name=\"Debug\" platform=\"Any CPU\">");
            // Options are emitted only when actually declared in the source project:
            // absent-from-source must stay distinguishable from an explicit value.
            var hasOptions = !string.IsNullOrEmpty(outputPath) || !string.IsNullOrEmpty(allowUnsafe);
            if (hasOptions)
            {
                sb.AppendLine("        <Options>");
                if (!string.IsNullOrEmpty(outputPath))
                {
                    sb.AppendLine($"          <OutputPath>{outputPath}</OutputPath>");
                }
                if (!string.IsNullOrEmpty(allowUnsafe))
                {
                    sb.AppendLine($"          <AllowUnsafe>{allowUnsafe.ToLower()}</AllowUnsafe>");
                }
                sb.AppendLine("        </Options>");
            }
            sb.AppendLine("      </Configuration>");

            // References are emitted in the XSD sequence order:
            // Reference*, ProjectReference*, PackageReference*.
            var references = allItems.Where(i =>
                    i.ItemType == "Reference" || i.ItemType == "PackageReference" || i.ItemType == "ProjectReference")
                .ToList();

            foreach (var r in references.Where(i => i.ItemType == "Reference"))
            {
                var hintPath = r.Metadata.FirstOrDefault(m => m.Name == "HintPath")?.Value;
                if (!string.IsNullOrEmpty(hintPath))
                {
                    var dir = Path.GetDirectoryName(hintPath)?.Replace("\\", "/");
                    sb.AppendLine($"      <Reference name=\"{r.Include}\" path=\"{dir}\"/>");
                }
            }

            foreach (var r in references.Where(i => i.ItemType == "ProjectReference"))
            {
                // sln/csproj Include paths are Windows-style; normalize separators
                // before extracting the project name (on Unix a backslash is not a
                // directory separator, so the whole path would become the name).
                var name = Path.GetFileNameWithoutExtension(r.Include.Replace('\\', '/'));
                sb.AppendLine($"      <Reference name=\"{name}\"/>");
            }

            foreach (var r in references.Where(i => i.ItemType == "PackageReference"))
            {
                var version = r.Metadata.FirstOrDefault(m => m.Name == "Version")?.Value;
                if (!string.IsNullOrEmpty(version))
                {
                    sb.AppendLine($"      <PackageReference Include=\"{r.Include}\" Version=\"{version}\"/>");
                }
                else
                {
                    sb.AppendLine($"      <PackageReference Include=\"{r.Include}\"/>");
                }
            }

            // <Files> capture: compile exclusions become an excluding Match, content
            // copy semantics become copyToOutput Matches. Derived Files replace any
            // preserved node; preservation is only a fallback for documents whose
            // csproj declares nothing to derive.
            var compileRemoveGlobs = allItems
                .Where(i => i.ItemType == "Compile" && !string.IsNullOrWhiteSpace(i.Remove))
                .SelectMany(i => i.Remove!.Split(';', StringSplitOptions.RemoveEmptyEntries))
                .Select(g => g.Trim().Replace('\\', '/'))
                .Where(g => g.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var contentMatches = allItems
                .Where(i => (string.Equals(i.ItemType, "None", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(i.ItemType, "Content", StringComparison.OrdinalIgnoreCase))
                    && (!string.IsNullOrEmpty(i.Update) || !string.IsNullOrEmpty(i.Include)))
                .Select(i =>
                {
                    var include = (!string.IsNullOrEmpty(i.Update) ? i.Update : i.Include).Replace('\\', '/');
                    var copy = i.Metadata.FirstOrDefault(m => m.Name == "CopyToOutputDirectory")?.Value ?? "";
                    return new { Include = include, Copy = copy };
                })
                .Where(c => !string.IsNullOrEmpty(c.Copy)
                            && !string.Equals(c.Copy, "Never", StringComparison.OrdinalIgnoreCase))
                .DistinctBy(c => c.Include)
                .ToList();

            var filesEmitted = false;
            if (compileRemoveGlobs.Count > 0 || contentMatches.Count > 0)
            {
                sb.AppendLine("      <Files>");
                if (compileRemoveGlobs.Count > 0)
                {
                    sb.AppendLine("        <Match path=\".\" pattern=\"*\" buildAction=\"Compile\">");
                    foreach (var glob in compileRemoveGlobs)
                    {
                        sb.AppendLine($"          <Exclude name=\"{glob}\" pattern=\"{glob}\"/>");
                    }
                    sb.AppendLine("        </Match>");
                }
                foreach (var c in contentMatches)
                {
                    var dir = Path.GetDirectoryName(c.Include)?.Replace('\\', '/');
                    var file = Path.GetFileName(c.Include);
                    if (string.IsNullOrEmpty(dir)) dir = ".";
                    sb.AppendLine(
                        $"        <Match path=\"{dir}\" pattern=\"{file}\" buildAction=\"None\" copyToOutput=\"{c.Copy}\"/>");
                }
                sb.AppendLine("      </Files>");
                filesEmitted = true;
            }

            // Preserving <Files> node if it exists (fallback: only when the source
            // csproj yielded nothing to derive).
            if (!filesEmitted && !string.IsNullOrEmpty(existingInnerContent))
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
            var parts = path.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                StringSplitOptions.RemoveEmptyEntries);
            return parts.Any(p => IgnoreList.Contains(p, StringComparer.OrdinalIgnoreCase));
        }
    }
}