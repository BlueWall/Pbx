# Changelog

All notable changes to Pbx are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- **Pbx-Oracle is now in-tree as `Pbx.Oracle/`** — the oracle testbed (hand-written
  ground-truth solution, `cycle.sh` nine-stage fidelity gate, publish recipe) ships as
  part of the Pbx distribution, so a single clone carries the engine and its most
  thorough verification suite. `OracleTestbed` now finds the oracle in-tree (env
  `PBX_ORACLE_ROOT` still wins; the legacy sibling `pbx-oracle` layout still
  resolves); `cycle.sh`'s default `PBX` now points at the repo-root `pbx` binary.
  The standalone `BlueWall/Pbx-Oracle` repository should be retired or archived to
  avoid divergence.

- **Pbx.Core now carries its own version** (`<Version>` in `Pbx.Core/Pbx.Core.csproj`,
  exposed via `Pbx.Core.CoreVersion`), reflecting the architecture: Core is the
  application/API and the CLI is one interface over it. The Core version is a
  SemVer API contract — MAJOR bumps only for breaking public-surface changes. The
  CLI banner shows `Pbx Core v…` and warns at startup if the loaded Core major
  differs from `SupportedCoreMajor` (the major the CLI was built and tested
  against), so interface implementors get an explicit signal instead of silent
  breakage. `./release.sh core` packs `Pbx.Core.<version>.nupkg` to
  `dist/core/` (self-tested: a consumer pinned to `[major.0.0, next-major.0.0)`
  must restore, a consumer pinned to a future major must not), so external
  implementors can depend on the contract via
  `<PackageReference Include="Pbx.Core" Version="[1.0.0,2.0.0)" />`.

### Fixed

- **Generated projects now set `<Deterministic>false</Deterministic>`**, mirroring
  the legacy classic-csproj default. The .NET SDK defaults `Deterministic` to
  `true`, which rejects wildcard `AssemblyVersion` strings (CS8357) present in
  OpenSim sources (e.g. `"0.7.6.*"` in
  `OpenSim/Framework/Servers/Properties/AssemblyInfo.cs`). With TASK-029
  compiling `AssemblyInfo.cs` files, the SDK default broke the OpenSim smoke
  test build; the generated main PropertyGroup now matches legacy behaviour.

- **AssemblyInfo.cs files are no longer excluded from compilation** in generated
  projects (TASK-029). The engine's automatic compile-exclusion baseline dropped
  `**/AssemblyInfo.cs` and `**/Properties/AssemblyInfo.cs`, silently discarding
  assembly-level attributes such as `[assembly: AddinRoot]`; OpenSim's
  `OpenSim.Region.Framework` root add-in was consequently never registered and
  dependent add-ins warned about missing dependencies on cold runs. The baseline
  is now `Tests/**;**/Tests/**;bin/**;obj/**;**/obj/**`, matching legacy
  Prebuild. Documents can still exclude these paths via an `Exclude` child on a
  `Match`.

## [1.0.0] — first public release

### prebuild.xml schema

- **Schema version control policy** (XSD_Version_Control): documents declare their
  schema `version`; Pbx enforces a minimum supported-version floor (1.20) plus exact
  per-version schema matching (decision-001: no fallback). Segment-wise numeric version
  comparison (`"1.9" < "1.20"`).
- **Embedded schemas 1.20 and 1.21.** Schema 1.21 promotes the fragment-only vocabulary
  to first-class, schema-validated elements: `Match@os` (OS-conditional compilation),
  the `<Link>` child element (output-path shaping), `<Assets>` (content item includes),
  and the `<Include>` element (document composition). 1.20 documents remain valid;
  use `pbx /migrate` to move a document to 1.21.
- **Declarative platform variants**: `<Variant condition="…" file="…"/>` children on
  `<Reference>` are passed through verbatim; `platformVariants="true"` is a documented
  shorthand preset expanding to `{name}.dll.linux` / `{name}.dll.win` copies.
- **Modular inclusion**: `<?include file="…"?>` processing instructions with glob support,
  included from any document; include paths resolve relative to the including document.
- **Test projects**: `type="Test"` projects, `DefaultTestFixtures` package injection,
  automatic test-fixture handling (xUnit default; NUnit documents pass through unchanged).
- **Publish profiles**: `<PublishProfiles>` with include-project sets, config anchors,
  exclude globs, and self-contained/single-file/trim shaping; `pbx /publish --profile <name>`
  executes `dotnet publish` for included executable projects and applies output shaping.
- **Options pipeline**: 16 modeled options map to SDK-style MSBuild properties with
  project-over-solution resolution; every other legacy option in the schema warns as
  intentionally unmodeled (no silent drops), with a documented warning catalog.

### Engine

- Generation of SDK-style `.csproj` files and a unified `.sln` from a single
  prebuild.xml document; deterministic MD5-of-name project GUIDs; config-conditional
  property groups; NoWarn baseline union.
- Reverse engineering: `pbx /csproj <project>` and `pbx /sln <solution>` sync live
  project state back into the document (round-trip stable).
- Name-based `<Reference name="…"/>` resolution to `ProjectReference` within the solution.
- Workspace clean: `pbx /clean [auto]` removes generated `.csproj`/`.sln` trees.

### CLI

- Verbs: generate (`/file`), clean (`/clean`), sync project (`/csproj`), sync solution
  (`/sln`), publish (`/publish`), plus `--dev`/`--strict`/`--target` modes.
- Non-zero exit codes on fatal errors for CI use.

### Packaging & distribution

- `release.sh` builds every distribution artifact locally (tool nupkg,
  RID archives, SHA256SUMS) with empirical self-tests.
- Installs as a .NET global tool (`dotnet tool install`).
- Self-contained single-file binaries for linux-x64, linux-arm64, osx-x64, osx-arm64,
  win-x64 with SHA256 checksums.
- Framework-dependent managed placement replicating the legacy OpenSim
  `bin/prebuild.dll` in-tree build integration.

### Testing

- xUnit suite (115 tests) including an oracle-testbed suite for modular inclusions,
  reverse-engineering round-trips, and XSD version compliance; all tests run against a
  sandbox copy — the checked-in oracle tree is never mutated.

### Documentation

- Full prebuild.xml schema reference and comprehensive annotated examples
  (`docs/PrebuildSchemaReference.md`, `docs/PrebuildExamples.md`).

[1.0.0]: https://github.com/PLACEHOLDER/compare/v1.0.0