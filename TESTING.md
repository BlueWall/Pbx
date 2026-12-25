# Pbx.Core Tests

Unit tests for the Pbx.Core library (xUnit, net8.0). Run everything with:

```bash
./run_tests.sh          # from the Pbx repo root
.\run_tests.bat         # Windows, from the Pbx repo root
```

Test parallelization is disabled assembly-wide (`AssemblyInfo.cs`) because the
suite swaps `Console.Out` to capture engine warnings; tests that assert on
warning text use `OracleTestbed.CaptureConsole`.

## Oracle testbed

`OracleTestbed.cs` locates the `Pbx.Oracle` solution (env `PBX_ORACLE_ROOT`,
otherwise walked up from the test assembly looking for `Pbx.Oracle/oracle/Oracle.sln`;
a legacy sibling `pbx-oracle` checkout is still accepted) and hands each test class
a pristine sandbox copy (bin/obj excluded) so generated output never touches
checked-in sources. The oracle projects are the ground
truth for reverse engineering: `Oracle.Core` (library, compile exclusion, content
copy), `Oracle.Cli` (executable, project reference), `Oracle.Tests` (test
project, package references).

## Test files

| File | Area |
|------|------|
| `ParserTests.cs` | Document parsing, schema version floor/strict-match errors, publish profiles, default test fixtures |
| `ModularInclusionTests.cs` | Modular inclusions: PI includes (exact path, `*` glob, `?` wildcard), `<Include>` element form, nested/transitive includes, circular-include guard, missing-include skip, fragment→Default-solution wrapping, forward generation from a modular document |
| `ReverseEngineeringOracleTests.cs` | `SyncToXml`/`SyncSolution` fidelity against the real oracle csproj/sln (type detection, exclusions, copy semantics, package references, solution identity, idempotency) plus the full reverse→forward round trip |
| `XsdVersionComplianceTests.cs` | XSD version compliance: contract version/namespace, embedded-schema inventory (1.20 + 1.21), minimum-supported-version floor (incl. lexicographic-vs-numeric ordering), strict matching above the floor, validation-skip characterization |
| `Schema121VocabularyTests.cs` | Schema 1.21 promoted vocabulary: `Match@os` (+ alias normalization, unknown-token warning), `Match/<Link>` child, `Assets`, modeled legacy options (PreBuildEvent/PostBuildEvent/GenerateDocumentation/XmlDocFile/KeyFile), 1.20→1.21 migration path |
| `LogTests.cs` | Verbosity gating (Quiet/Normal/Verbose) via `Pbx.Core.Log` |
| `MigrationTests.cs` | `SchemaContract.MigrateVersion` version/namespace rewriting and guard rails |
| `ReverseSyncTests.cs` | Synthetic reverse-engineering cases (type mapping, configuration, exclusions/copy) |
| `CopySemanticsTests.cs` | Match copyToOutput semantics |
| `FilesExcludeTests.cs` | `<Exclude>` children merge into Compile Remove / emit Remove groups |
| `OptionsPipelineTests.cs` | Options element pipeline, unmodeled-option warnings |
| `OutputPathLayoutTests.cs` | OutputPath layout rules |
| `OutputTypeTests.cs` | OutputType option handling (Exe/WinExe/Library/Module, case-insensitivity, invalid fallback) |
| `PlatformVariantReferenceTests.cs` | `platformVariants` shorthand and explicit `<Variant>` pass-through |
| `PublishProfileTests.cs` | Publish profile parsing and publication |
| `SolutionConfigTests.cs` | Solution-level configuration handling |
| `TestDetectionTests.cs` | `type="Test"` detection and fixture injection |
| `TfmTests.cs` | Target framework token mapping |
| `UnmodeledOptionsWarningTests.cs` | Audit F2/F7 warning behavior |

## Conventions

- Every test class that writes generated output implements `IDisposable` and
  deletes its temp/sandbox root.
- Never hand-edit generated output; fix the engine instead.
- Warning/error text assertions go through `OracleTestbed.CaptureConsole`.