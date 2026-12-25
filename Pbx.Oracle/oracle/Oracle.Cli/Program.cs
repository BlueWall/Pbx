using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Oracle.Core;

// Runtime self-check for the oracle application.
//
// Proves the *generated* build produces a working application, not merely a
// compiling one: it loads data/sample.json from the app base directory (which
// only works if the content-file copy semantics survived the round trip),
// exercises Oracle.Core, and exits 0 only when every assertion passes.

var failures = new List<string>();

var samplePath = Path.Combine(AppContext.BaseDirectory, "data", "sample.json");
if (!File.Exists(samplePath))
{
    Console.Error.WriteLine($"SELF-CHECK FAIL: content file not found at {samplePath}");
    Console.Error.WriteLine("ORACLE SELF-CHECK FAILED");
    return 1;
}

using var doc = JsonDocument.Parse(File.ReadAllText(samplePath));
var root = doc.RootElement;
var values = root.GetProperty("values").EnumerateArray().Select(e => e.GetInt32()).ToArray();

if (OracleText.Sum(values) != root.GetProperty("expectedSum").GetInt32())
    failures.Add("Sum mismatch");

var greeting = root.GetProperty("greeting").GetString() ?? string.Empty;
if (OracleText.Reverse(greeting) != root.GetProperty("expectedReverse").GetString())
    failures.Add("Reverse mismatch");

if (OracleText.IsPalindrome(greeting) != root.GetProperty("expectedPalindrome").GetBoolean())
    failures.Add("IsPalindrome mismatch");

if (failures.Count > 0)
{
    foreach (var failure in failures)
        Console.Error.WriteLine($"SELF-CHECK FAIL: {failure}");
    Console.Error.WriteLine("ORACLE SELF-CHECK FAILED");
    return 1;
}

Console.WriteLine("ORACLE SELF-CHECK OK");
return 0;
