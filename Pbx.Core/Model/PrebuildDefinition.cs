using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace Pbx.Core.Model
{
    [XmlRoot("Prebuild", Namespace = "http://dnpb.sourceforge.net/schemas/prebuild-1.10.xsd")]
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

        [XmlElement("Options")]
        public OptionsDefinition Options { get; set; } = new();
    }

    public class OptionsDefinition
    {
        [XmlElement("CompilerDefines")]
        public string CompilerDefines { get; set; } = "";

        [XmlElement("OptimizeCode")]
        public string OptimizeCode { get; set; } = "false";

        [XmlElement("AllowUnsafe")]
        public string AllowUnsafe { get; set; } = "false";

        [XmlElement("OutputPath")]
        public string OutputPath { get; set; } = "";

        [XmlElement("DebugInformation")]
        public string DebugInformation { get; set; } = "false";

        [XmlElement("SuppressWarnings")]
        public string SuppressWarnings { get; set; } = "";
        
        [XmlElement("AppendTargetFrameworkToOutputPath")]
        public string AppendTargetFrameworkToOutputPath { get; set; } = "true";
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

        public bool HasPath { get; set; }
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
