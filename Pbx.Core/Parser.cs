using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using Pbx.Core.Model;

namespace Pbx.Core
{
    public class Parser
    {
        private readonly HashSet<string> _visitedFiles = new();

        public PrebuildDefinition Parse(string filePath)
        {
            filePath = Path.GetFullPath(filePath);
            if (_visitedFiles.Contains(filePath))
            {
                Console.WriteLine($"WARNING: Circular inclusion detected: {filePath}. Skipping.");
                return new PrebuildDefinition();
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("prebuild.xml not found", filePath);
            }

            _visitedFiles.Add(filePath);

            try
            {
                var serializer = new XmlSerializer(typeof(PrebuildDefinition));
                PrebuildDefinition? definition;
                using (var reader = new StreamReader(filePath))
                {
                    definition = (PrebuildDefinition?)serializer.Deserialize(reader);
                }

                if (definition == null) return new PrebuildDefinition();

                // Process Inclusions
                var baseDir = Path.GetDirectoryName(filePath) ?? "";
                var mergedSolutions = new List<SolutionDefinition>(definition.Solutions);

                foreach (var include in definition.Includes)
                {
                    var includePath = Path.Combine(baseDir, include.File);
                    var includedDef = Parse(includePath);

                    foreach (var includedSol in includedDef.Solutions)
                    {
                        var existingSol = mergedSolutions.FirstOrDefault(s => s.Name == includedSol.Name);
                        if (existingSol != null)
                        {
                            existingSol.Projects.AddRange(includedSol.Projects);
                        }
                        else
                        {
                            mergedSolutions.Add(includedSol);
                        }
                    }
                }

                definition.Solutions = mergedSolutions;
                return definition;
            }
            finally
            {
                _visitedFiles.Remove(filePath);
            }
        }
    }
}
