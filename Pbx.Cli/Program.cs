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
            Console.WriteLine($"Pbx CLI v{ToolVersion}");
            Console.WriteLine("----------------");

            var options = ParseArguments(args);
            
            if (options.ShowHelp)
            {
                ShowUsage();
                return;
            }

            if (options.ContainsKey("tui"))
            {
                Console.WriteLine("TUI Mode Initializing...");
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
                        Console.WriteLine();
                        if (char.ToLower(key.KeyChar) != 'y')
                        {
                            Console.WriteLine("Clean aborted.");
                            return;
                        }
                    }
                    Console.WriteLine("[Step 1/1] Cleaning workspace...");
                    generator.Clean(rootDir);
                    Console.WriteLine("SUCCESS: Workspace cleaned.");
                }
                else if (options.ContainsKey("sln"))
                {
                    Console.WriteLine($"[Mode] Sync Solution: {options["sln"]} -> {xmlPath}");
                    generator.SyncSolution(options["sln"], xmlPath);
                    Console.WriteLine("SUCCESS: Solution sync completed.");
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
                            Console.WriteLine($"[Safety] Local prebuild.xml not found. Creating at: {localXml}");
                            CreateDefaultPrebuildXml(localXml);
                            targetXml = localXml;
                        }
                    }

                    // Uniform bootstrap: the target document must exist before any
                    // sync can merge into it (the --core path previously required
                    // a pre-existing document and died with "XML file not found").
                    if (!File.Exists(targetXml))
                    {
                        Console.WriteLine($"[Safety] Target prebuild.xml not found. Creating at: {targetXml}");
                        CreateDefaultPrebuildXml(targetXml);
                    }

                    Console.WriteLine($"[Mode] Sync Project: {csprojPath} -> {targetXml}");
                    generator.SyncToXml(csprojPath, targetXml);
                    Console.WriteLine("SUCCESS: Project sync completed.");
                }
                else
                {
                    if (!options.ContainsKey("file") && !File.Exists(xmlPath))
                    {
                        Console.WriteLine("ERROR: No prebuild.xml found in current directory, and no path specified via /file");
                        ShowUsage();
                        return;
                    }

                    string target = options.ContainsKey("target") ? options["target"] : "vs2022";
                    Console.WriteLine($"[Mode] Generate");
                    Console.WriteLine($"[Config] Target: {target}");
                    Console.WriteLine($"[Config] File: {xmlPath}");
                    
                    Console.WriteLine("[Step 1/2] Parsing Prebuild XML...");
                    var parser = new Parser();
                    var definition = parser.Parse(xmlPath);
                    Console.WriteLine("  Done.");

                    if (options.ContainsKey("publish"))
                    {
                        var profileName = options["publish"];
                        Console.WriteLine($"[Config] Publish Profile: {profileName}");
                        generator.Generate(definition, profileName);
                        RunPublishStep(definition, profileName, rootDir);
                    }
                    else
                    {
                        Console.WriteLine("[Step 2/2] Generating SDK Projects & Solution...");
                        generator.Generate(definition);
                        Console.WriteLine("SUCCESS: Generation completed.");
                    }
                }
                Console.WriteLine("----------------");
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"FATAL ERROR: {ex.Message}");
                if (ex.InnerException != null)
                {
                    Console.WriteLine($"DETAILS: {ex.InnerException.Message}");
                }
                Console.ResetColor();
                Environment.Exit(1);
            }
        }

        /// <summary>Tool version sourced from the assembly's InformationalVersion (set by &lt;Version&gt; in the csproj).</summary>
        private static string ToolVersion =>
            typeof(Program).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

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
                Console.WriteLine($"[publish] Skipping non-executable included project(s): {string.Join(", ", skipped)}");
            if (exeProjects.Count == 0)
            {
                Console.WriteLine("[publish] WARNING: no executable (Exe/WinExe) projects included; nothing to publish.");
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

                Console.WriteLine($"[publish] dotnet publish {project.Name} (-c {configuration}) -> {outDir}");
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
                    if (!string.IsNullOrWhiteSpace(stdout)) Console.WriteLine(stdout);
                    if (!string.IsNullOrWhiteSpace(stderr)) Console.Error.WriteLine(stderr);
                    throw new InvalidOperationException($"dotnet publish failed for {project.Name} (exit code {proc.ExitCode}).");
                }
            }

            PublishPostProcessor.Apply(outDir, profile);
            Console.WriteLine($"[publish] Profile '{profileName}': {exeProjects.Count} executable(s) published to {outDir}");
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

        private static void ShowUsage()
        {
            Console.WriteLine("Usage:");
            Console.WriteLine("  Generate:      pbx /file <path> [/target <version>] [/publish --profile <type>]");
            Console.WriteLine("  Sync Project:  pbx /csproj <project_path> [--core] [/file <path>]");
            Console.WriteLine("  Sync Solution: pbx /sln <solution_path> /file <path>");
            Console.WriteLine("  Clean:         pbx /clean [auto]");
            Console.WriteLine("  TUI:           pbx --tui");
            Console.WriteLine("");
            Console.WriteLine("Options:");
            Console.WriteLine("  --file, /file <path>     Path to prebuild.xml");
            Console.WriteLine("  --csproj, /csproj <path> Path to .csproj to sync FROM");
            Console.WriteLine("  --sln, /sln <path>       Path to .sln to sync FROM");
            Console.WriteLine("  --target, /target <v>    MSBuild target version (default: vs2022)");
            Console.WriteLine("  --publish, /publish      Publish included Exe projects via named profile");
            Console.WriteLine("                           (profile attrs: outputDirectory required, configuration defaults to Release,");
            Console.WriteLine("                            selfContained, runtimeIdentifier, singleFile, trimBinaries)");
            Console.WriteLine("  --core                   Bypass local discovery, use Master XML");
            Console.WriteLine("  --clean                  Remove all .csproj and .sln files recursively");
            Console.WriteLine("  --tui                    Launch interactive interface");
            Console.WriteLine("  --dev                    Developer mode: Omit suppression list");
            Console.WriteLine("  --strict                 Strict mode: Treat warnings as errors");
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
                else if (arg == "/?" || arg == "/help" || arg == "--help")
                {
                    options.ShowHelp = true;
                }
            }
            return options;
        }
    }

    internal class Options : Dictionary<string, string>
    {
        public bool ShowHelp { get; set; }
    }
}
