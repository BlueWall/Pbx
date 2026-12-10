using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace Pbx.Core.Model
{
    public class PublishProfile
    {
        [XmlAttribute("name")]
        public string Name { get; set; } = "";

        [XmlAttribute("outputDirectory")]
        public string OutputDirectory { get; set; } = "";

        [XmlAttribute("excludeGlobs")]
        public string ExcludeGlobs { get; set; } = "";

        [XmlAttribute("trimBinaries")]
        public bool TrimBinaries { get; set; } = false;

        /// <summary>Schema 1.21 (TASK-018): self-contained publish; requires a RuntimeIdentifier.</summary>
        [XmlAttribute("selfContained")]
        public bool SelfContained { get; set; } = false;

        /// <summary>Schema 1.21 (TASK-018): target runtime identifier (e.g. win-x64, linux-arm64).</summary>
        [XmlAttribute("runtimeIdentifier")]
        public string RuntimeIdentifier { get; set; } = "";

        /// <summary>Schema 1.21 (TASK-018): single-file publish (PublishSingleFile).</summary>
        [XmlAttribute("singleFile")]
        public bool SingleFile { get; set; } = false;

        /// <summary>
        /// Schema 1.21 (TASK-018): MSBuild configuration the profile properties are conditioned
        /// on, and the configuration `pbx /publish` passes to dotnet publish. Empty = "Release"
        /// for the publish run; empty also means the emitted property group is unconditional.
        /// </summary>
        [XmlAttribute("configuration")]
        public string Configuration { get; set; } = "";

        [XmlElement("IncludeProject")]
        public List<IncludeProject> IncludeProjects { get; set; } = new();

        [XmlElement("ConfigAnchor")]
        public List<ConfigAnchor> ConfigAnchors { get; set; } = new();
    }
}