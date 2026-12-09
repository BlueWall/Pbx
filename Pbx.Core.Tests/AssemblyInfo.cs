using Xunit;

// xunit runs test collections in parallel by default; several tests capture
// Console.Out globally (warning-capture assertions), which races across
// collections. The suite is fast (<1s), so serialize it assembly-wide.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
