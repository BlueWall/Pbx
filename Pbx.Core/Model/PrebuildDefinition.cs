using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace Pbx.Core.Model
{
    [XmlRoot("Prebuild", Namespace = "http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd")]
    public class PrebuildDefinition
    {
        [XmlAttribute("version")]
        public string Version { get; set; } = "1.0";

        [XmlElement("Include")]
        public List<IncludeDefinition> Includes { get; set; } = new();

        [XmlElement("Solution")]
        public List<SolutionDefinition> Solutions { get; set; } = new();

        [XmlArray("DefaultTestFixtures")]
        [XmlArrayItem("PackageReference")]
        public List<PackageReferenceDefinition> DefaultTestFixtures { get; set; } = new();

        [XmlElement("PublishProfiles")]
        public List<PublishProfile> PublishProfiles { get; set; } = new();
    }

    public class IncludeDefinition
    {
        [XmlAttribute("file")]
        public string File { get; set; } = "";
    }

    public class SolutionDefinition
    {
        [XmlAttribute("name")]
        public string Name { get; set; } = "";

        [XmlAttribute("path")]
        public string Path { get; set; } = "";

        [XmlAttribute("frameworkVersion")]
        public string FrameworkVersion { get; set; } = "";

        [XmlElement("Configuration")]
        public List<ConfigurationDefinition> Configurations { get; set; } = new();

        [XmlElement("Project")]
        public List<ProjectDefinition> Projects { get; set; } = new();
    }

    public class ConfigurationDefinition
    {
        [XmlAttribute("name")]
        public string Name { get; set; } = "";

        // Audit H3 / TASK-012: the platform attribute is schema-required and now
        // captured so .sln configuration keys can be derived from the document.
        [XmlAttribute("platform")]
        public string Platform { get; set; } = "";

        [XmlElement("Options")]
        public OptionsDefinition Options { get; set; } = new();
    }

    /// <summary>
    /// Options from a prebuild.xml &lt;Configuration&gt; element.
    /// All members are nullable: null means the element was absent from the source
    /// document. This preserves input fidelity (audit F7 / TASK-007) so the generator
    /// can distinguish "not specified" (inherit from solution level, or use its own
    /// default) from an explicitly stated value, and resolve project-over-solution
    /// inheritance per option.
    /// </summary>
    public class OptionsDefinition
    {
        [XmlElement("CompilerDefines")]
        public string? CompilerDefines { get; set; }

        [XmlElement("OptimizeCode")]
        public string? OptimizeCode { get; set; }

        [XmlElement("AllowUnsafe")]
        public string? AllowUnsafe { get; set; }

        [XmlElement("OutputPath")]
        public string? OutputPath { get; set; }

        [XmlElement("DebugInformation")]
        public string? DebugInformation { get; set; }

        [XmlElement("SuppressWarnings")]
        public string? SuppressWarnings { get; set; }

        [XmlElement("AppendTargetFrameworkToOutputPath")]
        public string? AppendTargetFrameworkToOutputPath { get; set; }

        [XmlElement("AppendRuntimeIdentifierToOutputPath")]
        public string? AppendRuntimeIdentifierToOutputPath { get; set; }

        [XmlElement("CheckUnderflowOverflow")]
        public string? CheckUnderflowOverflow { get; set; }

        [XmlElement("WarningLevel")]
        public string? WarningLevel { get; set; }

        [XmlElement("WarningsAsErrors")]
        public string? WarningsAsErrors { get; set; }

        [XmlElement("IncrementalBuild")]
        public string? IncrementalBuild { get; set; }

        [XmlElement("NoStdLib")]
        public string? NoStdLib { get; set; }

        [XmlElement("Prefer32Bit")]
        public string? Prefer32Bit { get; set; }

        [XmlElement("UseCommonOutputDirectory")]
        public string? UseCommonOutputDirectory { get; set; }

        [XmlElement("OutputType")]
        public string? OutputType { get; set; }

        // C# language version override. OpenSim test sources bind the classic
        // NUnit API (Assert.AreEqual) through nunit.framework.legacy, a binding
        // path the C# 14 compiler resolves via extension members; under a lower
        // default language version (net8.0 => C# 12) those call sites fail with
        // CS9202. Declaring LangVersion in the document keeps the language
        // environment document-driven instead of TFM-implicit.
        [XmlElement("LangVersion")]
        public string? LangVersion { get; set; }

        // Schema 1.21 / TASK-026: legacy build-event and documentation options
        // are now modeled with real SDK-style equivalents (PreBuildEvent /
        // PostBuildEvent properties, GenerateDocumentationFile + DocumentationFile,
        // SignAssembly + AssemblyOriginatorKeyFile) and no longer warn as
        // intentionally unmodeled.
        [XmlElement("PreBuildEvent")]
        public string? PreBuildEvent { get; set; }

        [XmlElement("PostBuildEvent")]
        public string? PostBuildEvent { get; set; }

        [XmlElement("GenerateDocumentation")]
        public string? GenerateDocumentation { get; set; }

        [XmlElement("XmlDocFile")]
        public string? XmlDocFile { get; set; }

        [XmlElement("KeyFile")]
        public string? KeyFile { get; set; }
    }

    public class ProjectDefinition
    {
        [XmlAttribute("name")]
        public string Name { get; set; } = "";

        [XmlAttribute("path")]
        public string Path { get; set; } = "";

        [XmlAttribute("type")]
        public string Type { get; set; } = "Library";

        [XmlElement("Configuration")]
        public List<ConfigurationDefinition> Configurations { get; set; } = new();

        [XmlElement("Reference")]
        public List<ReferenceDefinition> References { get; set; } = new();

        [XmlElement("ReferencePath")]
        public List<string> ReferencePaths { get; set; } = new();

        [XmlArray("Files")]
        [XmlArrayItem("Match")]
        public List<MatchDefinition> Files { get; set; } = new();

        [XmlArray("Assets")]
        [XmlArrayItem("Include")]
        public List<AssetIncludeDefinition> Assets { get; set; } = new();

        [XmlArray("PackageReferences")]
        [XmlArrayItem("PackageReference")]
        public List<PackageReferenceDefinition> PackageReferences { get; set; } = new();
    }

    public class AssetIncludeDefinition
    {
        [XmlAttribute("source")]
        public string Source { get; set; } = "";

        [XmlAttribute("destination")]
        public string Destination { get; set; } = "";
    }

    public class ReferenceDefinition
    {
        [XmlAttribute("name")]
        public string Name { get; set; } = "";

        [XmlAttribute("path")]
        public string Path { get; set; } = "";

        [XmlAttribute("localCopy")]
        public string LocalCopy { get; set; } = "false";

        // platformVariants="true": shorthand for the legacy convention — the
        // assembly ships in the common bin as {name}.dll.{linux|win} variants;
        // the generator emits OS-conditional reference groups instead of a single
        // plain-name HintPath reference. Explicit <Variant> child elements take
        // precedence and carry the engine's opinion out of the picture entirely.
        [XmlAttribute("platformVariants")]
        public bool PlatformVariants { get; set; }

        // Explicit, document-controlled variant taxonomy. When present, these are
        // passed through verbatim (condition + file) instead of the shorthand.
        public List<VariantDefinition> Variants { get; set; } = new List<VariantDefinition>();

        public bool HasPath { get; set; }
    }

    /// <summary>
    /// One declarative platform variant of a reference: an MSBuild condition and
    /// the variant file name it resolves to. The engine passes both through
    /// verbatim into the generated csproj (conditional ItemGroup + runtime copy).
    /// </summary>
    public class VariantDefinition
    {
        // MSBuild condition, e.g. "$([MSBuild]::IsOSPlatform('Windows'))".
        public string Condition { get; set; } = "";

        // Variant file name within the resolved variant directory,
        // e.g. "System.Drawing.Common.dll.win".
        public string File { get; set; } = "";
    }

    public class PackageReferenceDefinition
    {
        [XmlAttribute("Include")]
        public string Name { get; set; } = "";

        [XmlAttribute("Version")]
        public string Version { get; set; } = "";
    }

    public class MatchDefinition
    {
        [XmlAttribute("path")]
        public string Path { get; set; } = "";

        [XmlAttribute("pattern")]
        public string Pattern { get; set; } = "*";

        [XmlAttribute("recurse")]
        public string Recurse { get; set; } = "false";

        [XmlAttribute("buildAction")]
        public string BuildAction { get; set; } = "Compile";

        [XmlAttribute("os")]
        public string OS { get; set; } = "";

        [XmlElement("Link")]
        public string Link { get; set; } = "";

        // TASK-009: copy semantics. Mirrors the legacy MatchNode vocabulary and the
        // 1.20 XSD Match attributes; normalized and warned (never silently dropped)
        // in Generator.ProcessFiles.
        [XmlAttribute("copyToOutput")]
        public string CopyToOutput { get; set; } = "Never";

        [XmlAttribute("preservePath")]
        public string PreservePath { get; set; } = "false";

        [XmlAttribute("linkPath")]
        public string LinkPath { get; set; } = "";

        [XmlElement("Exclude")]
        public List<ExcludeDefinition> Excludes { get; set; } = new();
    }

    public class ExcludeDefinition
    {
        [XmlAttribute("name")]
        public string Name { get; set; } = "";

        [XmlAttribute("pattern")]
        public string Pattern { get; set; } = "";
    }
}
