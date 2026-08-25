using System;
using System.Xml.Serialization;

namespace Pbx.Core.Model
{
    public class ConfigAnchor
    {
        [XmlAttribute("source")]
        public string Source { get; set; } = "";

        [XmlAttribute("target")]
        public string Target { get; set; } = "";
    }
}