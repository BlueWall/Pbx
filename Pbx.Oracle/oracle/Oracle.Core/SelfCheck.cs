using System;
using System.Collections.Generic;
using System.Linq;

namespace Oracle.Core;

/// <summary>
/// Pure functions exercised by Oracle.Tests and by the Oracle.Cli runtime
/// self-check. Kept dependency-free so the oracle stays a clean benchmark.
/// </summary>
public static class OracleText
{
    public static string Reverse(string value)
    {
        var chars = value.ToCharArray();
        Array.Reverse(chars);
        return new string(chars);
    }

    public static bool IsPalindrome(string value)
    {
        var normalized = value.Replace(" ", string.Empty);
        return string.Equals(normalized, Reverse(normalized), StringComparison.OrdinalIgnoreCase);
    }

    public static int Sum(IEnumerable<int> values) => values.Sum();
}
