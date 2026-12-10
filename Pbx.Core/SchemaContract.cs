using System;
using System.Globalization;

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
        /// Minimum schema version Pbx will accept from a document (XSD_Version_Control
        /// policy): a document declaring a version below this floor is rejected with
        /// migration guidance, even if a matching schema happens to be embedded. Raise
        /// this when a breaking schema change ships; never lower it silently. The floor
        /// may equal or trail the current <see cref="Version"/>; it must never exceed
        /// it (enforced by TestMinSupportedVersionNeverExceedsCurrentVersion).
        /// </summary>
        public const string MinSupportedVersion = "1.20";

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
        /// Compares two dotted version strings segment-wise and numerically: "1.9" &lt; "1.20"
        /// (a lexicographic comparison would rank them the other way). Segments missing on
        /// the shorter version count as 0 ("1.20" == "1.20.0"); segments that do not parse
        /// as integers fall back to an ordinal comparison, so the result is deterministic
        /// for any input. Returns less than zero, zero, or greater than zero.
        /// </summary>
        public static int CompareVersions(string? left, string? right)
        {
            if (string.Equals(left, right, StringComparison.Ordinal))
                return 0;

            var l = (left ?? string.Empty).Split('.');
            var r = (right ?? string.Empty).Split('.');
            int segments = Math.Max(l.Length, r.Length);

            for (int i = 0; i < segments; i++)
            {
                string ls = i < l.Length ? l[i].Trim() : "0";
                string rs = i < r.Length ? r[i].Trim() : "0";

                if (int.TryParse(ls, NumberStyles.None, CultureInfo.InvariantCulture, out int ln) &&
                    int.TryParse(rs, NumberStyles.None, CultureInfo.InvariantCulture, out int rn))
                {
                    if (ln != rn)
                        return ln < rn ? -1 : 1;
                }
                else
                {
                    int cmp = string.CompareOrdinal(ls, rs);
                    if (cmp != 0)
                        return cmp;
                }
            }

            return 0;
        }

        /// <summary>
        /// Rewrites a versioned prebuild document's schema identity in place:
        /// the root &lt;Prebuild version="..."&gt; attribute and every schema
        /// namespace URI reference (prebuild-&lt;version&gt;.xsd) are moved to
        /// <paramref name="toVersion"/> (default: <see cref="Version"/>).
        /// Text-level and format-preserving; the caller should re-validate the
        /// result. Returns the input unchanged when it already declares the target
        /// version (idempotent).
        /// </summary>
        public static string MigrateVersion(string xml, string? toVersion = null)
        {
            var target = string.IsNullOrWhiteSpace(toVersion) ? Version : toVersion.Trim();

            var rootMatch = System.Text.RegularExpressions.Regex.Match(
                xml, @"<Prebuild\b[^>]*>", System.Text.RegularExpressions.RegexOptions.Singleline);
            if (!rootMatch.Success)
                throw new InvalidOperationException(
                    "No <Prebuild> root element found; nothing to migrate. Is this a versioned prebuild document?");

            var rootTag = rootMatch.Value;
            var versionAttr = System.Text.RegularExpressions.Regex.Match(rootTag, @"\bversion\s*=\s*""([^""]*)""");
            if (!versionAttr.Success)
                throw new InvalidOperationException(
                    $"The <Prebuild> root element declares no version attribute; nothing to migrate. " +
                    $"Add version=\"{target}\" or generate a fresh document.");

            var from = versionAttr.Groups[1].Value;
            if (string.Equals(from, target, StringComparison.Ordinal))
                return xml;

            var migratedRoot = rootTag.Replace(versionAttr.Value, $"version=\"{target}\"");
            return xml.Replace(rootTag, migratedRoot)
                      .Replace($"prebuild-{from}.xsd", $"prebuild-{target}.xsd");
        }

        /// <summary>
        /// Builds a minimal, engine-valid prebuild document for the current schema version.
        /// Must satisfy the embedded schema exactly (TASK-006): the current schema requires at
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