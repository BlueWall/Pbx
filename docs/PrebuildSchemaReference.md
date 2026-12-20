# Pbx prebuild.xml Schema Reference (schema versions 1.20–1.21)

Full verbose reference for the `prebuild.xml` document vocabulary: every element,
every attribute, its schema default, what the Pbx engine actually does with it, and
what it produces in the generated SDK-style `.csproj` / `.sln`.

Everything in this document was verified against the engine source
(`Pbx.Core/Parser.cs`, `Pbx.Core/Generator.cs`, `Pbx.Core/prebuild-1.20.xsd`, `Pbx.Core/prebuild-1.21.xsd`)
and against live `pbx` runs. Where the schema and the engine disagree, that is
called out explicitly — those disagreements are part of the documented surface.

Companion documents:

| Document | Contents |
| :--- | :--- |
| [PrebuildExamples.md](PrebuildExamples.md) | Comprehensive annotated examples, every construct in context |
| [Pbx.Cli.md](Pbx.Cli.md) | Command-line interface reference |
| [PublishDoc.md](PublishDoc.md) | Publish profiles in depth |
| [Pbx.Core.md](Pbx.Core.md) | Library API reference |

---

## Table of contents

1. [Document modes and schema validation](#1-document-modes-and-schema-validation)
2. [Includes: how documents are composed](#2-includes-how-documents-are-composed)
3. [The `Prebuild` root element](#3-the-prebuild-root-element)
4. [The `Solution` element](#4-the-solution-element)
5. [The `Configuration` element](#5-the-configuration-element)
6. [The `Options` element — every option](#6-the-options-element--every-option)
7. [The `Project` element](#7-the-project-element)
8. [References: `Reference`, `ReferencePath`, `ProjectReference`, `PackageReference`](#8-references)
9. [Platform variants: `platformVariants` and `<Variant>`](#9-platform-variants)
10. [Files: `Files`, `Match`, `Exclude`, `File`](#10-files)
11. [`Assets` (schema 1.21)](#11-assets-schema-121)
12. [`DefaultTestFixtures`](#12-defaulttestfixtures)
13. [`PublishProfiles`](#13-publishprofiles)
14. [Legacy schema-declared but engine-inert elements](#14-legacy-schema-declared-but-engine-inert-elements)
15. [Generated output anatomy](#15-generated-output-anatomy)
16. [Warning and error catalog](#16-warning-and-error-catalog)
17. [Fragment-only vocabulary summary](#17-fragment-only-vocabulary-summary)

---

## 1. Document modes and schema validation

A prebuild document runs in one of two modes, selected purely by its **root
element and the presence of the `version` attribute**:

### Versioned mode (validated)

```xml
<?xml version="1.0" encoding="utf-8"?>
<Prebuild version="1.20" xmlns="http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd">
  ...
</Prebuild>
```

When the root is `<Prebuild>` and `version` is present and non-empty, the parser
(`Parser.ValidateSchemaVersion`) enforces three gates, in order:

1. **Minimum supported version floor.** `SchemaContract.MinSupportedVersion` is
   currently `"1.20"`. Versions are compared **numerically per segment** (so
   `1.9 < 1.20`, which lexicographic ordering would get wrong). A document below
   the floor is rejected with migration guidance even if a matching schema existed:

   ```
   Schema Validation Error: The document schema version '1.10' is below the minimum
   supported version '1.20'. Pbx embeds schema version(s): [1.20, 1.21]. Migrate the
   prebuild.xml version attribute to a supported version.
   ```

2. **Strict schema matching (decision-001).** There must be an embedded schema
   named exactly `prebuild-{version}.xsd`. The engine embeds two schemas:
   **1.20** (the floor) and **1.21** (the contract version — what Pbx writes
   into new documents). Any other version string fails:

   ```
   Schema Validation Error: The requested version '1.22' was not found. Pbx embeds
   schema version(s): [1.20, 1.21]. Update the prebuild.xml version attribute to
   match (see decision-001: strict matching, no fallback).
   ```

3. **Content validation.** The document is validated against the embedded XSD
   (`XmlReader` with `ValidationType.Schema`; compiled schema sets are cached per
   version). Every schema error is collected and raised as a single
   `SchemaValidationException` listing `line {n}: {message}` entries. The build
   aborts.

Because XSD child ordering in a `sequence` compositor is enforced, **element
order inside the schema-declared containers is significant** (see §7 and §10).

### Fragment mode (unvalidated)

```xml
<Project name="SlipStream.Example" path="addon-modules/SlipStream/Src" ...>
  ...
</Project>
```

A document whose root is `<Project>` — or a `<Prebuild>` root with no `version`
attribute — is **not schema-validated at all**. This is how addon-module fragments
are written: they may use engine vocabulary the active XSD does not declare
without failing validation. Schema 1.21 promotes the four formerly
fragment-only constructs (`Match@os`, `<Link>` child elements, `<Assets>`,
`<Include>`) to first-class vocabulary, so they are now schema-declared in
versioned 1.21 documents (and rejected in 1.20 ones). A fragment's project is
wrapped by the parser into an implicit solution named `Default` and merged into
the including context (§2).

> **Practical rule:** versioned main documents must satisfy the XSD exactly
> (including child order and required attributes); fragments may use the full
> engine vocabulary, including any parts the active schema version does not model.

---

## 2. Includes: how documents are composed

Two include mechanisms exist. They are **not** equivalent:

| Mechanism | Syntax | Schema status in a versioned document |
| :--- | :--- | :--- |
| Processing instruction | `<?include file="path/or-glob" ?>` | Invisible to the XSD — always allowed |
| Element | `<Include file="path" />` | Declared in schema **1.21** (first-class); rejected in 1.20 versioned documents; allowed in fragments |

Both are honored by the parser at two levels: directly under the `<Prebuild>`
root, and inside a `<Solution>` element. (They are **not** processed inside
`<Project>` elements.)

### Path semantics

- Include paths are resolved **relative to the directory of the including
  document**, not the working directory. An include inside
  `addon-modules/SlipStream/prebuild.xml` resolves against that file's folder.
- The literal form (`frag.xml`) is resolved with `Path.Combine` and parsed as a
  document in its own right.
- The glob form (any path containing `*` or `?`, e.g.
  `addon-modules/*/prebuild*.xml`) expands one path segment at a time using the
  filesystem (`Directory.GetFileSystemEntries` per glob segment). Every matched
  file is parsed as a document. The main OpenSim `prebuild.xml` uses exactly
  this to pick up every `addon-modules/*/prebuild*.xml`.

### Merge semantics

- An included document with root `<Project>` contributes its single project to
  the **current solution** if the include sits inside a `<Solution>` element;
  otherwise it lands in an implicit top-level solution named `Default` (which
  gets its own `{Default}.sln` unless a real solution of that name exists).
- An included document with root `<Prebuild>` merges by solution name: projects
  are appended to a same-named solution in the target, or the solution is added.
- Missing includes produce `WARNING: Included file not found: … Skipping.` and
  are skipped (only the top-level `/file` document throws when missing).
- Circular inclusions are detected per file and skipped with a warning.

> **Gotcha:** because include paths are document-relative, moving a fragment
> changes what its own relative includes and its own `Match path` values resolve
> against. Keep fragment paths relative to the fragment.

---

## 3. The `Prebuild` root element

```xml
<Prebuild version="1.20" checkOsVars="false"
          xmlns="http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd">
```

| Attribute | Schema | Engine behavior |
| :--- | :--- | :--- |
| `version` | untyped (any) | Selects the embedded schema; drives the floor + strict-match gates (§1). Must be `1.20` or `1.21` — the embedded schema set. |
| `checkOsVars` | untyped (any) | **Inert.** Legacy Prebuild feature (OS variable expansion); Pbx does not implement it. Present-but-ignored; harmless. |

### Child element order (XSD `sequence`)

The XSD declares this exact sequence; in a versioned document the order is
enforced:

```
<Process>*              (must come first per sequence)
<PublishProfiles>?      (must precede DefaultTestFixtures)
<DefaultTestFixtures>?  (must precede Solution)
<Solution>              (exactly 1)
```

In practice: `<PublishProfiles>` and `<DefaultTestFixtures>` are top-level
siblings of `<Solution>`; `<Process>` is legacy and inert (§14).

---

## 4. The `Solution` element

```xml
<Solution name="OpenSim" path="." frameworkVersion="net8_0">
```

| Attribute | Schema default | Engine behavior |
| :--- | :--- | :--- |
| `name` | *(required)* | Output solution base name: `{name}.sln` is written into `Solution@path` (resolved under the pbx root, which is the directory of the `/file` document). Also the merge key when including other `<Prebuild>` documents. |
| `path` | `""` | Directory (relative to pbx root) where the `.sln` and the projects' output are rooted. Project `path` values are resolved relative to this directory. |
| `frameworkVersion` | *(none)* | **The only place TargetFramework comes from.** Token form is the legacy underscore style: `net8_0` → TFM `net8.0` (underscores become dots). Missing or structurally invalid → one-time warning, fallback `net8.0`. There is no hardcoded TFM in the emission path — the document drives it. |
| `activeConfig` | `Debug` | **Inert.** The generated `.sln` configuration set is derived from the document's `<Configuration>` elements instead (§15). |
| `version` | `1.0.0` | **Inert.** |

### Solution children

| Child | Behavior |
| :--- | :--- |
| `<Configuration>` | Solution-wide configuration definitions; their `<Options>` act as **defaults for every project in the solution** (per-option project override, §6). They also contribute `(name, platform)` pairs to the `.sln` configuration set. |
| `<Project>` | Project definitions (§7). |
| `<?include ?>` / `<Include>` | Composition (§2). Includes inside a `<Solution>` merge their projects **into this solution**. |

---

## 5. The `Configuration` element

```xml
<Configuration name="Debug" platform="Any CPU">
  <Options> ... </Options>
</Configuration>
```

| Attribute | Schema | Engine behavior |
| :--- | :--- | :--- |
| `name` | required | MSBuild configuration name (`$(Configuration)`). Generates a configuration-conditional `<PropertyGroup Condition="'$(Configuration)' == '{name}'">` in every project, and a solution configuration key. |
| `platform` | **required by the XSD** | Solution platform (`x86`, `x64`, `Any CPU`, …). Forms the `name|platform` key of the `.sln`. The parser accepts a blank platform and the `.sln` generator substitutes `Any CPU`; a versioned document must declare it because the XSD requires it. |

Configurations may appear at both solution level (defaults) and project level
(overrides). Resolution is **per option**, project-over-solution; an option
absent everywhere stays unset so the SDK's own default applies (§6).

---

## 6. The `Options` element — every option

`<Options>` is a child of `<Configuration>`. The parser recognizes 16 option
elements and maps them to MSBuild properties in a configuration-conditional
property group. Any other child of `<Options>` produces
`WARNING: <Options><name> appears n time(s) … not a recognized option element`.

### Modeled options (emitted)

Resolution for each option: **project-level value wins over solution-level**;
blank/absent resolves to "unset" (SDK default applies). Emission is
configuration-conditional: only configurations the document declares get a group.

| Option element | MSBuild property | Notes |
| :--- | :--- | :--- |
| `CompilerDefines` | `DefineConstants` | **Appended** to any constants defined elsewhere: emits `$(DefineConstants);{value}`. Semicolon-separated list. |
| `OptimizeCode` | `Optimize` | Boolean-ish; emitted verbatim when non-blank. |
| `AllowUnsafe` | `AllowUnsafeBlocks` | Note the main property group *always* presets `AllowUnsafeBlocks=True`; a document-declared value in a configuration group overrides it **for that configuration**. |
| `OutputPath` | `OutputPath` **and** `OutDir` | Mirrored into both because the main group presets `OutDir=bin/`; without mirroring the main-group `OutDir` would win. Relative paths resolve against the project directory at build time. This is the mechanism behind the unified `../../../bin/` layout. |
| `OutputType` | `OutputType` | Normalized case-insensitively against `Exe, WinExe, Library, Module`; `Test` maps to `Library`. Unrecognized values warn and fall back to the main-group value (derived from `Project@type`). |
| `WarningLevel` | `WarningLevel` | Integer 0–4 per the XSD. |
| `WarningsAsErrors` | `TreatWarningsAsErrors` | The `--strict` CLI flag always wins over the document value. |
| `SuppressWarnings` | `NoWarn` | **Unioned** with the generator's baseline suppression list (`1591;0162;0168;0219;8981;0612;0618;0414;SYSLIB0011;SYSLIB0014;CA1416;SYSLIB0039`), deduped. In `--dev` mode the baseline is omitted entirely, so document values stand alone. |
| `DebugInformation` | `DebugType` | `true` → `portable`; `false` → `none`. |
| `CheckUnderflowOverflow` | `CheckForOverflowUnderflow` | |
| `AppendTargetFrameworkToOutputPath` | same name | See §15 main-group interplay. |
| `AppendRuntimeIdentifierToOutputPath` | same name | See §15. |
| `PreBuildEvent` | `PreBuildEvent` | Schema 1.21 / TASK-026: emitted verbatim as an SDK-style MSBuild property (runs before build). |
| `PostBuildEvent` | `PostBuildEvent` | Schema 1.21 / TASK-026: emitted verbatim as an SDK-style MSBuild property (runs after every successful build). |
| `GenerateDocumentation` | `GenerateDocumentationFile` | Schema 1.21 / TASK-026: `true` → XML doc generation on. |
| `XmlDocFile` | `DocumentationFile` | Schema 1.21 / TASK-026: doc output path property. |
| `KeyFile` | `SignAssembly` + `AssemblyOriginatorKeyFile` | Schema 1.21 / TASK-026: `true`-gated strong-name signing properties. |
| `IncrementalBuild` | *(none)* | **Intentionally unmodeled** — warns with reason: incremental build is default SDK behavior; there is no direct property. |
| `NoStdLib` | *(none)* | **Intentionally unmodeled** — warns: SDK-style projects always reference the shared framework. |
| `Prefer32Bit` | *(none)* | **Intentionally unmodeled** — warns: legacy x86 targeting not applicable to net8.0. |
| `UseCommonOutputDirectory` | *(none)* | **Intentionally unmodeled** — warns: in SDK-style projects it suppresses reference copying to per-project output. |

The four "intentionally unmodeled" options above still parse without the
unknown-option warning (they are parser-known) and instead emit the
legacy-unmodeled warning with the documented reason. This is deliberate:
input fidelity is explicit rather than silent.

### Legacy options that warn as intentionally unmodeled

These are schema-declared legacy MSBuild options with no SDK-style mapping yet.
Using them produces a warning naming the reason; they are otherwise inert:

`RunPostBuildEvent`, `RunScript`, `PreBuildEventArgs`,
`PostBuildEventArgs`, `RegisterComInterop`, `RemoveIntegerChecks`,
`BaseAddress`, `FileAlignment` — plus the four above
(`UseCommonOutputDirectory`, `NoStdLib`, `IncrementalBuild`, `Prefer32Bit`).

Schema 1.21 / TASK-026 modeled five of the formerly-warned options
(`PreBuildEvent`, `PostBuildEvent`, `GenerateDocumentation`, `XmlDocFile`,
`KeyFile`); they now emit real SDK-style properties and no longer warn
(see the modeled-options table above).

If a document genuinely needs one of these (e.g. real post-build events), the
supported path is to model it in the engine and remove the warning entry — not
to hand-edit generated output.

---

## 7. The `Project` element

```xml
<Project name="OpenSim.Framework" path="OpenSim/Framework" type="Library"
         frameworkVersion="net8_0" language="C#" runtime="Microsoft" version="1.0.0">
```

### Attributes

| Attribute | XSD default | Engine behavior |
| :--- | :--- | :--- |
| `name` | *(required)* | Project identity: output file `{name}.csproj`, `.sln` entry name, ProjectReference resolution key (§8), GUID seed (`MD5(name)`). |
| `path` | `""` | Project directory, resolved relative to the **solution directory** (`Solution@path` under the pbx root). The generated csproj is written *inside* this directory as `{name}.csproj`. The directory need not pre-exist for generation, but the source tree under it is what `<Match>` globs see. |
| `type` | `Exe` (schema) / `Library` (parser) | **Mapping:** `Exe`, `WinExe` → `OutputType Exe`; `Library`, `Web`, `Test` → `OutputType Library`. `type="Test"` is the **only** test-project signal the engine uses (no name-substring heuristic). Note the schema/parser default mismatch: the XSD says `Exe`, the parser substitutes `Library` when the attribute is absent — in practice always declare `type` explicitly. `Web` is schema-valid but compiles as a plain library (no Web SDK mapping). |
| `frameworkVersion` | `v2_0` (legacy enum) | **Inert at project level.** The XSD enumerates only legacy `.NET Framework` tokens (`v2_0`…`v4_5_1`) — `net8_0` is not among them, so a versioned document *cannot* declare it here. TargetFramework comes exclusively from `Solution@frameworkVersion` (§4). |
| `language` | `C#` | **Inert** (schema enum `C#`/`VB.NET`). |
| `runtime` | `Microsoft` | **Inert** (schema enum `Microsoft`/`Mono`). |
| `version` | `1.0.0` | **Inert.** |
| `guid` | *(none)* | **Inert.** The `.sln` GUID is always `MD5(name)` (§15). |
| `designerFolder`, `filterGroups`, `icon`, `configFile`, `startupObject`, `rootNamespace`, `assemblyName`, `generateAssemblyInfoFile` | various | **All inert.** Declared for legacy fidelity; the engine never reads them. |

### Child element order (XSD `sequence` — enforced)

```
<Author>*            (inert)
<Description>?       (inert)
<Configuration>+     (REQUIRED — at least one; schema minOccurs=1)
<ReferencePath>*
<Reference>*
<ProjectReference>*  (inert — see §8)
<PackageReference>*
<Files>?
```

> **Required-child gotcha:** a versioned document's every `<Project>` must
> contain at least one `<Configuration>` child, placed after
> `Author`/`Description` and before `ReferencePath`/`Reference`/`Files`. The
> parser itself does not require it (fragments work without it), but schema
> validation does. Also note `<Files>` must come **after** all reference
> elements, and `<File>` elements (if used) must precede all `<Match>`
> elements within `<Files>` (§10).

### Project children

| Child | Behavior |
| :--- | :--- |
| `<Configuration>` | Per-project configuration definitions; options override solution-level per option (§5, §6). Contribute `(name, platform)` pairs to the `.sln` configuration set. |
| `<Reference>` | Assembly reference — see §8 for the full resolution algorithm. |
| `<ReferencePath>` | Search directory (relative to the project directory) for name-only `<Reference>` resolution: the engine looks for `{name}.dll` inside each listed directory. |
| `<ProjectReference>` | **Inert — the parser never reads it.** Express project-to-project references as `<Reference name="OtherProject"/>`; the engine resolves the name against solution projects and emits a real `<ProjectReference>` with a relative path (§8). |
| `<PackageReference>` | NuGet package: attributes `Include` (package id) and `Version`. **Attribute casing matters** — the parser looks up `Include`/`Version` case-sensitively, and the XSD enforces the spelling in versioned documents. A lowercase `include=` yields an empty `Include` (which the generator's post-pass then strips from the output). Omitting `Version` emits a `PackageReference` item with no version — MSBuild will reject it unless central package management supplies one; always declare `Version`. |
| `<Files>` | File matching: `<Match>` (and legacy `<File>`) — see §10. |
| `<Assets>` | Engine-only copy vocabulary; schema-undeclared (§11). |
| `<Author>`, `<Description>` | Inert (metadata only). |

---

## 8. References

`<Reference>` is the single workhorse: the engine decides what it becomes based
on the document data alone. Resolution proceeds in this order for each
`<Reference>` element:

1. **Platform variants** — if `platformVariants="true"` or any `<Variant>`
   child is present → OS-conditional reference groups plus a post-build copy
   target (§9).
2. **Name matches a project in the solution** → emits
   `<ProjectReference Include="{relative path to {name}.csproj}"/>`. The
   `.dll` suffix is stripped from the name before matching.
3. **`path` attribute present** → emits `<Reference>` with `<HintPath>`
   (path interpreted **relative to the project directory**; if it doesn't end
   in `.dll`/`.exe` it is treated as a directory and `{name}.dll` appended)
   plus `<ExcludeAssets>runtime</ExcludeAssets>`. A missing file at generation
   time produces `[WARNING] Reference 'X' not found at: …` but generation
   continues.
4. **No `path`** → the engine searches each `<ReferencePath>` directory
   (relative to the project directory) for `{name}.dll`:
   - Found → `<Reference>` + `<HintPath>` (relative) + `<ExcludeAssets>runtime</ExcludeAssets>`.
   - Not found and the name looks like a framework assembly (`System*`,
     `Microsoft.CSharp`, `mscorlib`, `netstandard` — but names containing
     `Drawing` or `Configuration` are excluded from this heuristic) → a bare
     `<PackageReference Include="{name}"/>` **with no Version** (resolved by
     the SDK's framework references / NuGet as available). Verified behavior:
     `<Reference name="System.Runtime"/>` and
     `<Reference name="Microsoft.CSharp"/>` become bare PackageReferences,
     while `<Reference name="System.Configuration"/>` (contains
     `Configuration`) does **not** — it falls through to the HintPath branch.
     (The engine carries a legacy special case that would add
     `<Private>False</Private>` for `Nini`/`SlipStream.Addins` inside this
     branch, but those names never match the system heuristic, so it is
     effectively unreachable.)
   - Not found otherwise → `<Reference>` + `<HintPath>` pointing at the
     **solution-root `bin/`** directory (the unified common-bin layout).

Additional reference facts:

- Duplicate suppression: a reference whose name already exists as a
  `Reference`/`ProjectReference`/`PackageReference` item in the project is
  skipped (case-insensitive).
- `<Reference name="Foo.dll">` and `<Reference name="Foo">` are equivalent
  (the `.dll` suffix is stripped).
- `localCopy` attribute: parsed but **inert** — SDK-style restore copies what
  the resolution implies; there is no per-reference local-copy knob.
- `version` attribute on `<Reference>`: schema-declared, **inert**.

`<ReferencePath>` elements are plain text values (one per search directory),
trimmed, non-empty only.

---

## 9. Platform variants

Platform-variant references exist for assemblies that ship in the common `bin`
as **per-OS files** (e.g. OpenSim's `System.Drawing.Common.dll.linux` /
`.dll.win`). Two declaration styles:

### Shorthand preset

```xml
<Reference name="System.Drawing.Common" platformVariants="true"/>
```

Expands to two OS-conditional item groups:

- `{name}.dll.linux` — condition `$([MSBuild]::IsOSPlatform('Linux')) or $([MSBuild]::IsOSPlatform('OSX'))`
- `{name}.dll.win` — condition `$([MSBuild]::IsOSPlatform('Windows'))`

(The `.linux` variant serves Linux **and** macOS, mirroring the legacy
`runprebuild.sh` behavior of treating any non-Windows host as the linux
variant.)

### Explicit taxonomy (document wins)

```xml
<Reference name="Some.Assembly">
  <Variant condition="$([MSBuild]::IsOSPlatform('Linux'))" file="some.dll.linux"/>
  <Variant condition="$([MSBuild]::IsOSPlatform('Windows'))" file="some.dll.win"/>
  <Variant condition="$([MSBuild]::IsOSPlatform('OSX'))"    file="some.dll.osx"/>
</Reference>
```

`condition` and `file` are **passed through verbatim** — the engine contributes
no opinion. Explicit `<Variant>` children win outright; the shorthand preset is
never consulted for a reference that declares them.

### What gets emitted

- One `<ItemGroup Condition="{condition}">` per variant, containing
  `<Reference Include="{name}">`.
- When the variant files exist **on disk at generation time**, each reference
  gets `<HintPath>` (relative) + `<ExcludeAssets>runtime</ExcludeAssets>`.
  Variant directory resolution mirrors normal reference resolution: `path`
  attribute → `<ReferencePath>`s → solution-root `bin/`. When no directory
  contains the variant files, the conditional references are still emitted
  (document stays the source of truth) but without HintPath, and the generator
  warns `[WARNING] Platform variant 'X' for reference 'Y' not found at: …`.
- A `<Target Name="CopyPlatformVariantAssemblies" AfterTargets="Build">` is
  injected into every csproj that has variant references, copying
  `{variant file}` → `{name}.dll` (plain name) in the common bin after build,
  OS-conditioned per variant. This replaces the legacy manual `cp` step — the
  solution carries its own runtime-placement instruction.

---

## 10. Files

`<Files>` contains zero or more legacy `<File>` elements (schema-declared but
**engine-inert**; they must precede all `<Match>` elements in a versioned
document) and one or more `<Match>` elements — the real file-selection
vocabulary.

### `<Match>` attributes

| Attribute | XSD default | Engine behavior |
| :--- | :--- | :--- |
| `path` | *(none)* | Directory scope, **relative to the project directory**. `.` or empty = project root. Cross-boundary scopes (starting `..`) reach into sibling trees. A path containing `bin`, `obj`, or `.git` segments is rejected with a warning and skipped. |
| `pattern` | *(none)* | **Required.** File glob relative to `path` (e.g. `*.cs`, `data/*.json`). With `recurse="true"` the pattern is prefixed with `**/` (unless it already contains `**`). |
| `recurse` | `false` | `true` → recursive glob (`**/` prefix). |
| `buildAction` | `Compile` | MSBuild item type: `None`, `Compile`, `Content`, `EmbeddedResource`, `ApplicationDefinition`, `Page`. |
| `copyToOutput` | `Never` | `Never` \| `Always` \| `PreserveNewest` → `CopyToOutputDirectory` metadata. Invalid values warn and fall back to `Never`. **Inert for `Compile` and `EmbeddedResource` item types** (compiling/copy semantics don't combine) — the generator warns and ignores. |
| `preservePath` | *(none)* | `true` → output keeps the source directory structure via the `RecursiveDir` `TargetPath` idiom. Requires an active `copyToOutput`. |
| `linkPath` | *(none)* | Prefix directory for the `TargetPath` idiom (`linkPath/%(RecursiveDir)%(Filename)%(Extension)`). Requires an active `copyToOutput`. |
| `os` | 1.21+ | **Schema 1.21.** `windows`/`win`, `linux`/`unix`, `osx`/`macos`/`darwin` (case-insensitive; aliases normalized) → the match is emitted into an OS-conditional `<ItemGroup>` (`$([MSBuild]::IsOSPlatform(...))`). Unknown tokens warn and stay unconditional. Using `os` in a **1.20** versioned document fails schema validation. |
| `useRegex`, `resourceName`, `subType`, `link` (attribute) | various | **Inert.** Schema-declared legacy attributes the engine never reads. Note the asymmetry below for `Link`. |

### The `Link` asymmetry (resolved in 1.21)

Linking an item under a different output name is expressed by a **`<Link>`
child element** of `<Match>` (engine reads it; emits `<Link>` item metadata).
Schema **1.21 declares the child element**, so versioned 1.21 documents can
express links directly. The legacy `link` *attribute* remains inert at every
version. In **1.20** documents the child element is undeclared and fails
content validation — there, use `copyToOutput` + `linkPath` (TargetPath idiom)
or keep the link need in a fragment.

### What happens to each match

- **Standard compile matches** (`buildAction="Compile"`, no `os`, no `Link`
  child, non-cross-boundary `path`) are **skipped entirely** — the SDK's
  implicit globbing already compiles in-tree `.cs` files; the generator's
  `EnableDefaultCompileItems=true` main-group property covers them. They are
  not silently dropped: this is the intended "nothing to emit" case.
- **Cross-boundary compile matches** (`path` starting `..`) get an explicit
  `<Compile Include>` item, so sibling-tree sources compile into this project.
- **`EmbeddedResource` matches** synthesize a wildcard item
  (`{path}/**/{pattern}` when recursive).
- **`Content`/`None` matches** emit explicit items with copy semantics per the
  table above.
- `<Exclude>` children of `<Match>` (TASK-008) become MSBuild `Remove` globs:
  scoped to the owning `Match` path; a bare name (no wildcards) excludes both
  the entry itself and everything beneath it (`name` and `name/**`); wildcard
  patterns translate directly. Compile excludes merge into the project's
  `<Compile Remove>` list (deduped); other build actions get their own
  `<ItemType Remove>` group.

### Automatic compile-exclusion baseline

Every generated csproj carries:

```xml
<Compile Remove="Tests/**;**/Tests/**;bin/**;obj/**;**/obj/**" />
```

plus, automatically, `{rel}/**` entries for every **sibling sub-project
directory** nested under this project's path — so nested projects' sources are
never double-compiled. Document-declared `<Exclude>` globs append to this list.

In-tree `AssemblyInfo.cs` files are **not** excluded (TASK-029): the
assembly-level attributes they declare (e.g. `[assembly: AddinRoot]`) are part
of the build, matching legacy Prebuild, which compiled them unconditionally.
A document that needs the old pbx behavior can re-add the exclusion with an
`<Exclude>` child on a `<Match>`.

---

## 11. `Assets` (schema 1.21)

```xml
<Assets>
  <Include source="assets/**" destination="assets"/>
</Assets>
```

Parsed by the engine into `Content` items with
`CopyToOutputDirectory=PreserveNewest`, `CopyToPublishDirectory=PreserveNewest`,
and `Link={destination}` when a destination is given. Declared in schema
**1.21** (`<Assets>` child of `<Project>`): usable in versioned 1.21
documents. In **1.20** documents it is undeclared and fails content validation
(fragment-mode documents remain exempt at every version).

---

## 12. `DefaultTestFixtures`

```xml
<DefaultTestFixtures>
  <PackageReference Include="NUnit" Version="4.6.1"/>
  <PackageReference Include="NUnit3TestAdapter" Version="4.6.0"/>
  <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.9.0"/>
</DefaultTestFixtures>
```

Top-level sibling of `<Solution>`. Every package listed here is injected into
**every project with `type="Test"`** (deduped against packages the project
already declares, case-insensitive). Test-project detection keys off
`Project@type="Test"` **only** — there is no name-substring heuristic. This is
how a document guarantees every test project gets the same runner stack without
repeating it per fragment.

---

## 13. `PublishProfiles`

Full detail in [PublishDoc.md](PublishDoc.md). Summary of the vocabulary:

```xml
<PublishProfiles>
  <Profile name="Release" outputDirectory="bin/Release"
           excludeGlobs="*.pdb;*.xml" trimBinaries="true"
           selfContained="false" runtimeIdentifier="" singleFile="false"
           configuration="Release">
    <IncludeProject name="MyApp"/>
    <ConfigAnchor source="appsettings.json" target="appsettings.Release.json"/>
  </Profile>
</PublishProfiles>
```

| Attribute | Behavior |
| :--- | :--- |
| `name` | Profile identity; `pbx /publish --profile {name}` selects it. An unknown name is a hard error listing available profiles (no silent fall-through). |
| `outputDirectory` | Published artifact directory; **required when publishing**. |
| `excludeGlobs` | Semicolon-separated globs removed from the published tree (post-publish step). |
| `trimBinaries` | `PublishTrimmed=true`. |
| `selfContained` | `SelfContained=true`; requires `runtimeIdentifier` (missing RID → early warning). |
| `runtimeIdentifier` | Emitted as `RuntimeIdentifier`. |
| `singleFile` | `PublishSingleFile=true`. |
| `configuration` | Conditions the profile property group on `$(Configuration)`; also the configuration `pbx /publish` passes to `dotnet publish`. Empty = unconditional group. |
| `<IncludeProject name>` | Selects projects (by `Project@name`, searched across all solutions) whose csproj receive the profile property group; missing projects warn. |
| `<ConfigAnchor source/target>` | Post-publish file rename/copy applied by the CLI publish step. |

---

## 14. Legacy schema-declared but engine-inert elements

These exist in the XSD for lineage fidelity with the original .NET Prebuild
tool. The Pbx parser never reads them; they are safe to leave out (and must be
omitted from documents that need to validate — well, they validate *because*
they're declared, but they do nothing):

| Element | Legacy purpose | Status |
| :--- | :--- | :--- |
| `<Process>` | Prebuild process/exec hooks | Inert |
| `<DatabaseProject>` / `<DatabaseReference>` | Legacy database project support | Inert |
| `<EmbeddedSolution>` | Nested solution grouping | Inert |
| `Prebuild@checkOsVars` | OS variable expansion | Inert |
| `Solution@activeConfig`, `Solution@version` | IDE metadata | Inert |
| `Project@designerFolder/filterGroups/icon/configFile/version/guid/language/runtime/startupObject/rootNamespace/assemblyName/generateAssemblyInfoFile` | Legacy IDE/assembly metadata | Inert |
| `Project@Author`, `Project@Description` | Metadata | Inert |
| `Project@ProjectReference` element | Would express project refs | Inert — use `<Reference name>` instead (§8) |
| `Match@useRegex/resourceName/subType/link` | Legacy attributes | Inert (§10) |
| `<File>` element | Legacy explicit file list | Inert (§10) |

---

## 15. Generated output anatomy

### `.csproj` — main property group (always emitted)

| Property | Value | Source |
| :--- | :--- | :--- |
| `TargetFramework` | e.g. `net8.0` | `Solution@frameworkVersion` token (§4) |
| `OutputType` | `Exe` or `Library` | `Project@type` (§7) |
| `ImplicitUsings` | `disable` | engine policy |
| `AllowUnsafeBlocks` | `True` | engine policy (config group may override per configuration) |
| `AppendTargetFrameworkToOutputPath` / `AppendRuntimeIdentifierToOutputPath` | `false` | engine policy (document options may override per configuration) |
| `EnableDefaultCompileItems` | `true` | engine policy — in-tree `.cs` files compile implicitly |
| `GenerateAssemblyInfo` | `false` | engine policy (in-tree `AssemblyInfo.cs` files compile as ordinary sources and supply assembly-level attributes; SDK generation stays off to avoid duplicates — TASK-029) |
| `EnableUnsafeBinaryFormatterSerialization` | `true` | engine policy (OpenSim lineage) |
| `CopyLocalLockFileAssemblies` | `true` | engine policy — restores land in the output directory |
| `PublishDir`, `OutDir`, `OutputPath` | `bin/` | engine default; document `Options/OutputPath` overrides per configuration (mirrored into `OutputPath` **and** `OutDir`) |
| `NoWarn` | baseline list | omitted in `--dev` mode (§6) |
| `TreatWarningsAsErrors` | `true` | only with `--strict` (§6) |

### `.csproj` — post-processing passes

After MSBuild's `ProjectRootElement.Save`, the generator applies three textual
passes: the `<Project>` tag is rewritten to carry `Sdk="Microsoft.NET.Sdk"`;
empty `Include=""` attributes are stripped; the platform-variant copy target
(§9) is injected before `</Project>`. **Never hand-edit generated csproj
content** — fix the document or the engine instead.

### `.sln`

- Format `12.00`, Visual Studio 17 header.
- One project entry per `Project`, type GUID
  `{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}` (C#), project GUID =
  `MD5(Project@name)` upper-hex — deterministic across machines and runs.
- Configuration set = union of solution-level and every project's
  `<Configuration>` elements, first-seen order, blank platform → `Any CPU`;
  a document with no configurations at all falls back to
  `Debug|Any CPU` + `Release|Any CPU`. Every project is mapped onto every
  configuration (`ActiveCfg` + `Build.0`).

---

## 16. Warning and error catalog

| Message | Cause | Severity |
| :--- | :--- | :--- |
| `Schema Validation Error: … below the minimum supported version …` | `version` below floor | Fatal |
| `Schema Validation Error: The requested version … was not found …` | no embedded schema for `version` | Fatal |
| `FATAL ERROR: Schema validation failed …` (line list) | content violates the XSD | Fatal |
| `WARNING: <name> appears n time(s) … intentionally not emitted …` | legacy unmodeled option (§6) | Warning |
| `WARNING: <Options><name> … not a recognized option element` | unknown `<Options>` child | Warning |
| `WARNING: frameworkVersion is not declared on <Solution>; falling back to TargetFramework 'net8.0'.` | missing solution token | Warning (once) |
| `WARNING: frameworkVersion 'X' is not a recognizable target framework moniker …` | malformed token | Warning (once) |
| `WARNING: Options/OutputType value 'X' is not a recognized MSBuild OutputType …` | bad option value | Warning |
| `WARNING: Invalid copyToOutput value … treating as 'Never'.` | bad enum value | Warning |
| `WARNING: Invalid preservePath value … treating as 'false'.` | bad boolean | Warning |
| `WARNING: copy semantics … have no effect for build action 'Compile' …` | copy attrs on compile/EmbeddedResource match | Warning |
| `WARNING: preservePath/linkPath require copyToOutput=…` | copy attrs without active copy | Warning |
| `[WARNING] Reference 'X' not found at: …` | `path` attribute points at a missing file | Warning |
| `[WARNING] Platform variant 'X' for reference 'Y' not found at: …` | variant file missing at generation | Warning |
| `WARNING: Match node targets ignored directory …` | `Match path` contains bin/obj/.git | Warning (match skipped) |
| `WARNING: Included file not found: … Skipping.` | missing include | Warning |
| `WARNING: Circular inclusion detected: … Skipping.` | include cycle | Warning |
| `WARNING: Project 'X' not found for publish profile 'Y'` | `IncludeProject` names unknown project | Warning |
| `WARNING: publish profile 'X' sets selfContained=true without a runtimeIdentifier …` | profile misconfiguration | Warning |
| `Publish profile 'X' was not found. Available profile(s): …` | `pbx /publish --profile` typo | Fatal |
| `ERROR: No prebuild.xml found in current directory, and no path specified via /file` | missing default document | Fatal |

---

## 17. Fragment-only vocabulary summary (cleared by 1.21)

The four formerly fragment-only constructs are **schema-declared in 1.21** and
therefore usable in versioned 1.21 documents:

| Vocabulary | Where | Status |
| :--- | :--- | :--- |
| `<Include file="…"/>` element | Prebuild / Solution level | 1.21 first-class |
| `Match@os` | `<Match>` | 1.21 first-class (aliases normalized) |
| `<Link>` child element of `<Match>` | `<Match>` | 1.21 first-class |
| `<Assets><Include source destination/></Assets>` | `<Project>` | 1.21 first-class |

In **1.20** versioned documents these four still fail content validation;
fragment-mode documents remain exempt at every version. Everything else
engine-honored is schema-declared (whether or not the engine actually consumes
it — see the inert tables above).