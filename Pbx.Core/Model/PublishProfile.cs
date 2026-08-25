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

        [XmlElement("IncludeProject")]
        public List<IncludeProject> IncludeProjects { get; set; } = new();

        [XmlElement("ConfigAnchor")]
        public List<ConfigAnchor> ConfigAnchors { get; set; } = new();
    }
}