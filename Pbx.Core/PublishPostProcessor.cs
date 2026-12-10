using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Pbx.Core.Model;

namespace Pbx.Core
{
    /// <summary>
    /// Post-publish output shaping for publish profiles (TASK-018; docs/PublishDoc.md).
    /// Applied by the CLI publish step after `dotnet publish` has produced the tree:
    /// <list type="bullet">
    /// <item><description><b>excludeGlobs</b>: semicolon-separated patterns; matching files
    /// are removed from the published tree. A pattern without a directory separator matches
    /// file names; a pattern containing '/' matches the full relative path. '*' and '?'
    /// are the only wildcards.</description></item>
    /// <item><description><b>ConfigAnchor</b>: renames a file in the published tree from
    /// <c>source</c> to <c>target</c> (both relative to the output directory). A missing
    /// source is surfaced as a warning, never silently ignored.</description></item>
    /// </list>
    /// </summary>
    public static class PublishPostProcessor
    {
        /// <summary>Applies all profile-declared output shaping to a published tree.</summary>
        public static void Apply(string outputDirectory, PublishProfile profile)
        {
            ApplyExcludeGlobs(outputDirectory, profile.ExcludeGlobs);
            ApplyConfigAnchors(outputDirectory, profile);
        }

        /// <summary>Removes files matched by the profile's excludeGlobs patterns.</summary>
        public static void ApplyExcludeGlobs(string outputDirectory, string excludeGlobs)
        {
            if (string.IsNullOrWhiteSpace(excludeGlobs)) return;

            var patterns = excludeGlobs
                .Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim())
                .Where(p => p.Length > 0)
                .ToList();
            if (patterns.Count == 0) return;

            var files = Directory.EnumerateFiles(outputDirectory, "*", SearchOption.AllDirectories).ToList();
            var removed = new List<string>();
            foreach (var file in files)
            {
                var rel = Path.GetRelativePath(outputDirectory, file).Replace('\\', '/');
                if (patterns.Any(pattern => Matches(pattern, rel)))
                {
                    File.Delete(file);
                    removed.Add(rel);
                }
            }

            Console.WriteLine($"[publish] excludeGlobs: removed {removed.Count} file(s)" +
                (removed.Count > 0 && removed.Count <= 10 ? $" [{string.Join(", ", removed)}]" : ""));
        }

        /// <summary>Renames published files per the profile's ConfigAnchor mappings.</summary>
        public static void ApplyConfigAnchors(string outputDirectory, PublishProfile profile)
        {
            foreach (var anchor in profile.ConfigAnchors)
            {
                if (string.IsNullOrEmpty(anchor.Source) || string.IsNullOrEmpty(anchor.Target))
                {
                    Console.WriteLine($"WARNING: publish profile '{profile.Name}' declares a ConfigAnchor " +
                        "with empty source/target; skipped");
                    continue;
                }

                var src = Path.Combine(outputDirectory, anchor.Source);
                var dst = Path.Combine(outputDirectory, anchor.Target);
                if (!File.Exists(src))
                {
                    Console.WriteLine($"WARNING: publish profile '{profile.Name}' ConfigAnchor source " +
                        $"'{anchor.Source}' not found in published output; skipped");
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dst))!);
                File.Move(src, dst, overwrite: true);
                Console.WriteLine($"[publish] ConfigAnchor: {anchor.Source} -> {anchor.Target}");
            }
        }

        /// <summary>
        /// Simple wildcard matcher: patterns without '/' match the file name; patterns
        /// containing '/' match the full relative path. Supports '*' and '?'.
        /// </summary>
        internal static bool Matches(string pattern, string relativePath)
        {
            var target = pattern.Contains('/') ? relativePath : Path.GetFileName(relativePath);
            return WildcardMatch(pattern, target);
        }

        private static bool WildcardMatch(string pattern, string input)
        {
            var sb = new StringBuilder("^");
            foreach (var c in pattern)
            {
                if (c == '*') sb.Append(".*");
                else if (c == '?') sb.Append('.');
                else sb.Append(Regex.Escape(c.ToString()));
            }
            sb.Append('$');
            return Regex.IsMatch(input, sb.ToString());
        }
    }
}