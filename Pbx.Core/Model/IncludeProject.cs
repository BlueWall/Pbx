using System;
using System.Xml.Serialization;

namespace Pbx.Core.Model
{
    public class IncludeProject
    {
        [XmlAttribute("name")]
        public string Name { get; set; } = "";
    }
}