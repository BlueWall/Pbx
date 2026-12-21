using System.Reflection;

namespace Pbx.Core
{
    /// <summary>
    /// Core library version, surfaced in the pbx banner and <c>pbx /version</c>.
    /// Single source of truth: the <c>&lt;Version&gt;</c> property in Pbx.Core.csproj,
    /// which the SDK injects as <see cref="AssemblyInformationalVersionAttribute"/>.
    ///
    /// <para>
    /// <b>Versioning contract:</b> Pbx.Core is the application; the CLI (and any
    /// future interface built on it) is a consumer of its public API. The Core
    /// version follows Semantic Versioning as an API contract:
    /// </para>
    /// <list type="bullet">
    /// <item><description><b>MAJOR</b> — breaking change to Pbx.Core's public surface
    /// (removed/renamed members, changed semantics). Consumers that bind to a
    /// different major must be reviewed and adapted; the CLI warns at startup
    /// when the loaded Core major differs from the one it was built against.</description></item>
    /// <item><description><b>MINOR</b> — backwards-compatible addition (new members,
    /// new schema vocabulary, new options).</description></item>
    /// <item><description><b>PATCH</b> — behavioural fix with no interface change.</description></item>
    /// </list>
    /// </summary>
    public static class CoreVersion
    {
        /// <summary>The full version string (e.g. "1.0.0"); "0.0.0" if metadata is absent.</summary>
        public static string Value =>
            typeof(CoreVersion).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

        /// <summary>MAJOR component of <see cref="Value"/>; bumped only for breaking API changes.</summary>
        public static int Major => Segment(0);

        /// <summary>MINOR component of <see cref="Value"/>.</summary>
        public static int Minor => Segment(1);

        /// <summary>PATCH component of <see cref="Value"/>.</summary>
        public static int Patch => Segment(2);

        private static int Segment(int index)
        {
            var parts = Value.Split('.');
            return parts.Length > index && int.TryParse(parts[index], out var n) ? n : 0;
        }
    }
}