using System;

namespace Pbx.Core
{
    /// <summary>
    /// Single source of truth for the prebuild schema contract (audit F3 / TASK-003).
    /// Per decision-001, Pbx demands an exact schema-version match: no fallback.
    /// Every document Pbx itself creates (e.g. the CLI safety template) must be
    /// generated from this contract so it can never drift from the embedded schema.
    /// </summary>
    public static class SchemaContract
    {
        /// <summary>Schema version value required on the &lt;Prebuild version="..."&gt; attribute.</summary>
        public const string Version = "1.21";

        /// <summary>
        /// Target namespace declared by the embedded prebuild-1.21.xsd. The namespace URI
        /// tracks the schema version (clean-break pattern, TASK-004 / decision-001); documents
        /// must use this URI to be consistent with the schema file itself.
        /// </summary>
        public const string TargetNamespace = "http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd";

        /// <summary>Embedded resource logical name for the current schema, as used by Parser.ValidateSchemaVersion.</summary>
        public static string SchemaResourceName =>
            typeof(SchemaContract).Assembly.GetName().Name + ".prebuild-" + Version + ".xsd";

        /// <summary>
        /// Builds a minimal, engine-valid prebuild document for the current schema version.
        /// Must satisfy the embedded schema exactly (TASK-006): the 1.21 schema requires at
        /// least one Configuration per Solution, and every Configuration requires name+platform.
        /// </summary>
        public static string CreateTemplateXml()
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                $"<Prebuild version=\"{Version}\" xmlns=\"{TargetNamespace}\">\n" +
                "  <Solution name=\"Default\">\n" +
                "    <Configuration name=\"Debug\" platform=\"Any CPU\" />\n" +
                "    <Configuration name=\"Release\" platform=\"Any CPU\" />\n" +
                "  </Solution>\n" +
                "</Prebuild>";
        }
    }
}