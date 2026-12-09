using System;
using System.Collections.Generic;
using System.IO;
using Pbx.Core;
using Microsoft.Build.Locator;

namespace Pbx.Cli
{
    class Program
    {
        static void Main(string[] args)
        {
            MSBuildLocator.RegisterDefaults();
            Console.WriteLine("Pbx CLI v1.0.0");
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
                        Console.WriteLine($"[Config] Publish Profile: {options["publish"]}");
                        generator.Generate(definition, options["publish"]);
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
            Console.WriteLine("  --publish, /publish      Specify publish profile");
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
