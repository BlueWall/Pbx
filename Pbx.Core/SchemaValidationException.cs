using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Pbx.Core
{
    /// <summary>
    /// Thrown when a prebuild document fails validation against the embedded schema
    /// (audit F6 / TASK-006; decision-001 strict contract, no fallback).
    /// The message names the offending document and summarizes the schema errors;
    /// <see cref="Errors"/> carries the full list for programmatic consumers.
    /// </summary>
    public class SchemaValidationException : Exception
    {
        /// <summary>Full path of the document that failed validation.</summary>
        public string FilePath { get; }

        /// <summary>Schema version the document was validated against.</summary>
        public string SchemaVersion { get; }

        /// <summary>All schema validation errors, formatted as "line N: message".</summary>
        public IReadOnlyList<string> Errors { get; }

        public SchemaValidationException(string filePath, string schemaVersion, IReadOnlyList<string> errors)
            : base(BuildMessage(filePath, schemaVersion, errors))
        {
            FilePath = filePath;
            SchemaVersion = schemaVersion;
            Errors = errors;
        }

        private const int MaxErrorsShown = 20;

        private static string BuildMessage(string filePath, string schemaVersion, IReadOnlyList<string> errors)
        {
            var sb = new StringBuilder();
            sb.Append($"Schema validation failed for '{filePath}' against embedded schema version '{schemaVersion}': ")
              .Append(errors.Count).Append(errors.Count == 1 ? " error" : " errors").Append(':');
            foreach (var error in errors.Take(MaxErrorsShown))
                sb.Append("\n  - ").Append(error);
            if (errors.Count > MaxErrorsShown)
                sb.Append($"\n  ... and {errors.Count - MaxErrorsShown} more.");
            return sb.ToString();
        }
    }
}