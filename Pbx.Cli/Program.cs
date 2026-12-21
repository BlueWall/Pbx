using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Linq;
using Pbx.Core;
using Pbx.Core.Model;
using Microsoft.Build.Locator;

namespace Pbx.Cli
{
    class Program
    {
        static void Main(string[] args)
        {
            MSBuildLocator.RegisterDefaults();

        var options = ParseArguments(args);

            if (options.ContainsKey("quiet")) Log.Verbosity = LogVerbosity.Quiet;
            if (options.ContainsKey("verbose")) Log.Verbosity = LogVerbosity.Verbose;

            // Data verbs produce machine-readable output: keep stdout clean
            // (no banner) so redirection works (e.g. pbx /schema 1.20 > x.xsd).
            bool dataVerb = options.ContainsKey("version") || options.ContainsKey("schema") || options.ContainsKey("validate");
            if (!dataVerb)
            {
                Log.Info($"Pbx CLI v{ToolVersion}");
                Log.Info($"Pbx Core v{CoreVersion.Value}");
                Log.Info("----------------");
                CheckCoreCompatibility();
            }

            if (options.ShowHelp)
            {
                ShowUsage();
                return;
            }

            if (options.ContainsKey("version"))
            {
                ShowVersion();
                return;
            }

            if (options.ContainsKey("validate"))
            {
                Environment.Exit(ValidateDocument(options["validate"]));
                return;
            }

            if (options.ContainsKey("schema"))
            {
                Environment.Exit(DumpSchema(options["schema"]));
                return;
            }

            if (options.ContainsKey("migrate"))
            {
                Environment.Exit(MigrateDocument(options["migrate"], options.ContainsKey("to") ? options["to"] : null));
                return;
            }

            if (options.ContainsKey("tui"))
            {
                Log.Info("TUI Mode Initializing...");
                return;
            }

            string xmlPath = options.ContainsKey("file") ? options["file"] : "prebuild.xml";
            string rootDir = Path.GetDirectoryName(Path.GetFullPath(xmlPath)) ?? Directory.GetCurrentDirectory();

            try
            {
                var generator = new Generator(rootDir);
                if (options.ContainsKey("dev")) generator.DevMode = true;
                if (options.ContainsKey("strict")) generator.StrictMode = true;

                if (options.ContainsKey("clean"))
                {
                    bool auto = options["clean"] == "auto";
                    if (!auto)
                    {
                        Console.Write("Are you sure you want to clean all .csproj and .sln files? (y/N): ");
                        var key = Console.ReadKey();
                        Log.Info("");
                        if (char.ToLower(key.KeyChar) != 'y')
                        {
                            Log.Info("Clean aborted.");
                            return;
                        }
                    }
                    Log.Info("[Step 1/1] Cleaning workspace...");
                    generator.Clean(rootDir);
                    Log.Info("SUCCESS: Workspace cleaned.");
                }
                else if (options.ContainsKey("sln"))
                {
                    Log.Info($"[Mode] Sync Solution: {options["sln"]} -> {xmlPath}");
                    generator.SyncSolution(options["sln"], xmlPath);
                    Log.Info("SUCCESS: Solution sync completed.");
                }
                else if (options.ContainsKey("csproj"))
                {
                    string csprojPath = options["csproj"];
                    string targetXml = xmlPath;

                    if (!options.ContainsKey("core"))
                    {
                        var csprojPathFull = Path.GetFullPath(csprojPath);
                        var csprojDir = Path.GetDirectoryName(csprojPathFull) ?? "";
                        var localXml = Path.Combine(csprojDir, "prebuild.xml");
                        
                        if (File.Exists(localXml))
                        {
                            targetXml = localXml;
                        }
                        else
                        {
                            Log.Info($"[Safety] Local prebuild.xml not found. Creating at: {localXml}");
                            CreateDefaultPrebuildXml(localXml);
                            targetXml = localXml;
                        }
                    }

                    // Uniform bootstrap: the target document must exist before any
                    // sync can merge into it (the --core path previously required
                    // a pre-existing document and died with "XML file not found").
                    if (!File.Exists(targetXml))
                    {
                        Log.Info($"[Safety] Target prebuild.xml not found. Creating at: {targetXml}");
                        CreateDefaultPrebuildXml(targetXml);
                    }

                    Log.Info($"[Mode] Sync Project: {csprojPath} -> {targetXml}");
                    generator.SyncToXml(csprojPath, targetXml);
                    Log.Info("SUCCESS: Project sync completed.");
                }
                else
                {
                    if (!options.ContainsKey("file") && !File.Exists(xmlPath))
                    {
                        Log.Error("ERROR: No prebuild.xml found in current directory, and no path specified via /file");
                        ShowUsage();
                        Environment.Exit(1);
                        return;
                    }

                    string target = options.ContainsKey("target") ? options["target"] : "vs2022";
                    Log.Info($"[Mode] Generate");
                    Log.Info($"[Config] Target: {target}");
                    Log.Info($"[Config] File: {xmlPath}");
                    
                    Log.Info("[Step 1/2] Parsing Prebuild XML...");
                    var parser = new Parser();
                    var definition = parser.Parse(xmlPath);
                    Log.Info("  Done.");

                    if (options.ContainsKey("publish"))
                    {
                        var profileName = options["publish"];
                        Log.Info($"[Config] Publish Profile: {profileName}");
                        generator.Generate(definition, profileName);
                        RunPublishStep(definition, profileName, rootDir);
                    }
                    else
                    {
                        Log.Info("[Step 2/2] Generating SDK Projects & Solution...");
                        generator.Generate(definition);
                        Log.Info("SUCCESS: Generation completed.");
                    }
                }
                Log.Info("----------------");
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Log.Error($"FATAL ERROR: {ex.Message}");
                if (ex.InnerException != null)
                {
                    Log.Error($"DETAILS: {ex.InnerException.Message}");
                }
                Console.ResetColor();
                Environment.Exit(1);
            }
        }

        /// <summary>Tool version sourced from the assembly's InformationalVersion (set by &lt;Version&gt; in the csproj).</summary>
        private static string ToolVersion =>
            typeof(Program).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

        /// <summary>
        /// MAJOR version of Pbx.Core this interface was built and tested against.
        /// Pbx.Core is the application/API; the CLI is one of its interfaces. A
        /// Core MAJOR bump signals breaking API changes: interfaces built on Core
        /// must be reviewed when this number changes (see Pbx.Core.CoreVersion).
        /// </summary>
        private const int SupportedCoreMajor = 1;

        /// <summary>Warns when the loaded Core library has a different MAJOR version than this CLI was built against.</summary>
        private static void CheckCoreCompatibility()
        {
            if (CoreVersion.Major != SupportedCoreMajor)
            {
                Log.Warn($"Pbx Core major version mismatch: CLI built against Core v{SupportedCoreMajor}.x, " +
                         $"loaded Core is v{CoreVersion.Value}. Interface changes may be required.");
            }
        }

        /// <summary>
        /// TASK-018: executes `dotnet publish` for every executable (Exe/WinExe) project
        /// included in the named publish profile, then applies the profile's output
        /// shaping (excludeGlobs removal, ConfigAnchor renames) to the published tree.
        /// Mirrors docs/PublishDoc.md semantics.
        /// </summary>
        private static void RunPublishStep(PrebuildDefinition definition, string profileName, string rootDir)
        {
            var profile = definition.PublishProfiles.FirstOrDefault(p => p.Name == profileName)
                ?? throw new InvalidOperationException($"Publish profile '{profileName}' was not found.");

            if (string.IsNullOrEmpty(profile.OutputDirectory))
                throw new InvalidOperationException(
                    $"Publish profile '{profileName}' must declare an outputDirectory attribute.");

            var configuration = string.IsNullOrEmpty(profile.Configuration) ? "Release" : profile.Configuration;
            var outDir = Path.GetFullPath(Path.Combine(rootDir, profile.OutputDirectory));
            Directory.CreateDirectory(outDir);

            var included = new HashSet<string>(profile.IncludeProjects.Select(p => p.Name));
            var allIncluded = definition.Solutions.SelectMany(s => s.Projects).Where(p => included.Contains(p.Name)).ToList();
            var exeProjects = allIncluded.Where(IsExecutable).ToList();
            var skipped = allIncluded.Where(p => !IsExecutable(p)).Select(p => p.Name).ToList();
            if (skipped.Count > 0)
                Log.Info($"[publish] Skipping non-executable included project(s): {string.Join(", ", skipped)}");
            if (exeProjects.Count == 0)
            {
                Log.Info("[publish] WARNING: no executable (Exe/WinExe) projects included; nothing to publish.");
                return;
            }

            foreach (var project in exeProjects)
            {
                // Mirrors Generator.GenerateProject's output layout:
                // <root>/<solution path>/<project path>/<name>.csproj
                var solution = definition.Solutions.First(s => s.Projects.Contains(project));
                var csproj = Path.Combine(rootDir, solution.Path, project.Path, $"{project.Name}.csproj");
                if (!File.Exists(csproj))
                    throw new InvalidOperationException($"Generated project not found: {csproj}");

                Log.Info($"[publish] dotnet publish {project.Name} (-c {configuration}) -> {outDir}");
                var psi = new ProcessStartInfo("dotnet",
                    $"publish \"{csproj}\" -c {configuration} -o \"{outDir}\" --nologo -v q")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                };
                using var proc = Process.Start(psi)!;
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0)
                {
                    if (!string.IsNullOrWhiteSpace(stdout)) Log.Info(stdout);
                    if (!string.IsNullOrWhiteSpace(stderr)) Log.Error(stderr);
                    throw new InvalidOperationException($"dotnet publish failed for {project.Name} (exit code {proc.ExitCode}).");
                }
            }

            PublishPostProcessor.Apply(outDir, profile);
            Log.Info($"[publish] Profile '{profileName}': {exeProjects.Count} executable(s) published to {outDir}");
        }

        private static bool IsExecutable(ProjectDefinition project)
        {
            var t = project.Type ?? "";
            return t.Equals("Exe", StringComparison.OrdinalIgnoreCase) || t.Equals("WinExe", StringComparison.OrdinalIgnoreCase);
        }

        private static void CreateDefaultPrebuildXml(string path)
        {
            // Schema contract lives in Pbx.Core so the template can never drift
            // from the engine's embedded schema (audit F3 / decision-001).
            string content = SchemaContract.CreateTemplateXml();
            File.WriteAllText(path, content);
        }

        /// <summary>Tool + schema version information (pbx /version). Always emitted — an explicit query.</summary>
        private static void ShowVersion()
        {
            Log.Always($"pbx {ToolVersion}");
            Log.Always($"Pbx Core v{CoreVersion.Value} (major {CoreVersion.Major}, supported by this CLI: {SupportedCoreMajor})");
            Log.Always($"Schema versions embedded: {string.Join(", ", Parser.AvailableSchemaVersions)}");
            Log.Always($"Schema version floor: {SchemaContract.MinSupportedVersion}");
            Log.Always($"Current schema version (used for new documents): {SchemaContract.Version}");
        }

        /// <summary>Schema-validates a document without writing anything (pbx /validate). Returns the process exit code.</summary>
        private static int ValidateDocument(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) path = "prebuild.xml";
            try
            {
                new Parser().Parse(path);
                Log.Always($"VALID: {path}");
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error($"INVALID: {ex.Message}");
                return 1;
            }
        }

        /// <summary>Lists embedded schema versions, or dumps one to stdout (pbx /schema [version]).</summary>
        private static int DumpSchema(string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                Log.Always($"Embedded schema versions: {string.Join(", ", Parser.AvailableSchemaVersions)}");
                Log.Always($"Current: {SchemaContract.Version}  (floor: {SchemaContract.MinSupportedVersion})");
                return 0;
            }
            try
            {
                // Data query: write raw to stdout so redirection captures clean schema text.
                Console.Out.Write(Parser.ReadEmbeddedSchema(version.Trim()));
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error(ex.Message);
                return 1;
            }
        }

        /// <summary>Upgrades a document's schema version in place (pbx /migrate). The rewrite is
        /// deterministic and format-preserving; the result is re-validated after writing.</summary>
        private static int MigrateDocument(string path, string? toVersion)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                Log.Error("ERROR: /migrate requires a document path: pbx /migrate <prebuild.xml> [--to <version>]");
                return 1;
            }
            if (!File.Exists(path))
            {
                Log.Error($"ERROR: Document not found: {path}");
                return 1;
            }
            // Fail fast on an unknown target version BEFORE touching the file.
            if (!string.IsNullOrWhiteSpace(toVersion) &&
                !Parser.AvailableSchemaVersions.Contains(toVersion.Trim()))
            {
                Log.Error($"ERROR: schema version '{toVersion}' is not embedded; " +
                          $"available: [{string.Join(", ", Parser.AvailableSchemaVersions)}]. Nothing was written.");
                return 1;
            }
            try
            {
                var original = File.ReadAllText(path);
                var migrated = SchemaContract.MigrateVersion(original, toVersion);
                if (string.Equals(original, migrated, StringComparison.Ordinal))
                {
                    Log.Info($"Already at target schema version: {path}");
                    return 0;
                }
                File.WriteAllText(path, migrated);
                Log.Info($"Migrated in place: {path}");
                // Confirm the rewritten document parses and validates against the target schema.
                new Parser().Parse(path);
                Log.Info("VALID: migrated document parses and validates cleanly.");
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error($"MIGRATE ERROR: {ex.Message}");
                return 1;
            }
        }

        private static void ShowUsage()
        {
            Log.Always("Usage:");
            Log.Always("  Generate:      pbx /file <path> [/target <version>] [/publish --profile <type>]");
            Log.Always("  Sync Project:  pbx /csproj <project_path> [--core] [/file <path>]");
            Log.Always("  Sync Solution: pbx /sln <solution_path> /file <path>");
            Log.Always("  Clean:         pbx /clean [auto]");
            Log.Always("  Validate:      pbx /validate [path]                  Schema-validate a document (no writes; exit 1 on failure)");
            Log.Always("  Schema:        pbx /schema [version]                 List embedded schema versions, or dump one to stdout");
            Log.Always("  Migrate:       pbx /migrate <path> [--to <version>]  Upgrade a document's schema version in place");
            Log.Always("  Version:       pbx /version                          Tool + schema version information");
            Log.Always("  TUI:           pbx --tui");
            Log.Always("");
            Log.Always("Options:");
            Log.Always("  --file, /file <path>     Path to prebuild.xml");
            Log.Always("  --csproj, /csproj <path> Path to .csproj to sync FROM");
            Log.Always("  --sln, /sln <path>       Path to .sln to sync FROM");
            Log.Always("  --target, /target <v>    MSBuild target version (default: vs2022)");
            Log.Always("  --publish, /publish      Publish included Exe projects via named profile");
            Log.Always("                           (profile attrs: outputDirectory required, configuration defaults to Release,");
            Log.Always("                            selfContained, runtimeIdentifier, singleFile, trimBinaries)");
            Log.Always("  --core                   Bypass local discovery, use Master XML");
            Log.Always("  --clean                  Remove all .csproj and .sln files recursively");
            Log.Always("  --tui                    Launch interactive interface");
            Log.Always("  --dev                    Developer mode: Omit suppression list");
            Log.Always("  --strict                 Strict mode: Treat warnings as errors");
            Log.Always("  --to <version>            Target schema version for /migrate (default: current contract version)");
            Log.Always("  --quiet, -q              Errors only (stderr); hides info/warning progress output");
            Log.Always("  --verbose, -v            Debug-level output");
        }

        private static Options ParseArguments(string[] args)
        {
            var options = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                var arg = args[i].ToLower();
                if ((arg == "/file" || arg == "--file") && i + 1 < args.Length)
                {
                    options["file"] = args[++i];
                }
                else if ((arg == "/csproj" || arg == "--csproj") && i + 1 < args.Length)
                {
                    options["csproj"] = args[++i];
                }
                else if ((arg == "/sln" || arg == "--sln") && i + 1 < args.Length)
                {
                    options["sln"] = args[++i];
                }
                else if ((arg == "/target" || arg == "--target") && i + 1 < args.Length)
                {
                    options["target"] = args[++i];
                }
                else if (arg == "/clean" || arg == "--clean")
                {
                    options["clean"] = (i + 1 < args.Length && args[i+1].ToLower() == "auto") ? "auto" : "prompt";
                    if (options["clean"] == "auto") i++;
                }
                else if ((arg == "/publish" || arg == "--publish"))
                {
                    if (i + 2 < args.Length && args[i+1] == "--profile")
                    {
                        options["publish"] = args[i+2];
                        i += 2;
                    }
                    else
                    {
                        options["publish"] = "default";
                    }
                }
                else if (arg == "/core" || arg == "--core")
                {
                    options["core"] = "true";
                }
                else if (arg == "/tui" || arg == "--tui")
                {
                    options["tui"] = "true";
                }
                else if (arg == "/dev" || arg == "--dev")
                {
                    options["dev"] = "true";
                }
                else if (arg == "/strict" || arg == "--strict")
                {
                    options["strict"] = "true";
                }
                else if (arg == "/version" || arg == "--version")
                {
                    options["version"] = "true";
                }
                else if (arg == "/validate" || arg == "--validate")
                {
                    options["validate"] = PeekOperand(args, ref i);
                }
                else if (arg == "/schema" || arg == "--schema")
                {
                    options["schema"] = PeekOperand(args, ref i);
                }
                else if (arg == "/migrate" || arg == "--migrate")
                {
                    options["migrate"] = PeekOperand(args, ref i);
                }
                else if (arg == "--to")
                {
                    options["to"] = i + 1 < args.Length ? args[++i] : "";
                }
                else if (arg == "--quiet" || arg == "-q")
                {
                    options["quiet"] = "true";
                }
                else if (arg == "--verbose" || arg == "-v")
                {
                    options["verbose"] = "true";
                }
                else if (arg == "/?" || arg == "/help" || arg == "--help")
                {
                    options.ShowHelp = true;
                }
            }
            return options;
        }

        /// <summary>
        /// Consumes the next argument as a value operand only when present and not
        /// a known flag. Returns "" when absent. Absolute paths (which begin with
        /// '/') are values, not flags — only the CLI's own flag tokens are excluded.
        /// </summary>
        private static readonly HashSet<string> KnownFlags = new(StringComparer.Ordinal)
        {
            "/file", "--file", "/csproj", "--csproj", "/sln", "--sln", "/target", "--target",
            "/publish", "--publish", "/core", "--core", "/clean", "--clean", "/tui", "--tui",
            "/dev", "--dev", "/strict", "--strict", "/validate", "--validate", "/schema", "--schema",
            "/migrate", "--migrate", "/version", "--version", "/?", "/help", "--help",
            "--to", "--quiet", "-q", "--verbose", "-v"
        };

        private static string PeekOperand(string[] args, ref int i)
        {
            if (i + 1 < args.Length && !KnownFlags.Contains(args[i + 1]))
                return args[++i];
            return "";
        }
    }

    internal class Options : Dictionary<string, string>
    {
        public bool ShowHelp { get; set; }
    }
}
