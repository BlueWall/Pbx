# Pbx prebuild.xml — Comprehensive Examples

Every example in this document uses vocabulary verified against the engine
(`Pbx.Core` parser/generator) and live `pbx` runs. For the full element/attribute
reference — defaults, resolution rules, MSBuild mapping, inert vocabulary — see
[PrebuildSchemaReference.md](PrebuildSchemaReference.md).

Contents:

1. [Minimal versioned document](#1-minimal-versioned-document)
2. [Addon-module fragment](#2-addon-module-fragment)
3. [Modular inclusion layout (the OpenSim pattern)](#3-modular-inclusion-layout-the-opensim-pattern)
4. [A document exercising every construct](#4-a-document-exercising-every-construct)
5. [Platform variants](#5-platform-variants)
6. [Test projects with DefaultTestFixtures](#6-test-projects-with-defaulttestfixtures)
7. [Publish profiles](#7-publish-profiles)
8. [Reverse engineering (sync)](#8-reverse-engineering-sync)
9. [Recipes](#9-recipes)
10. [Common pitfalls](#10-common-pitfalls)
11. [Schema 1.21 full vocabulary](#11-schema-121-full-vocabulary)

---

## 1. Minimal versioned document

The smallest document that generates a solution and one library. Note the
required shape: `<Prebuild version="1.20">` triggers full schema validation,
every `<Project>` must declare at least one `<Configuration>`, and
`Solution@frameworkVersion` is the only source of the target framework.

```xml
<?xml version="1.0" encoding="utf-8"?>
<Prebuild version="1.20" xmlns="http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd">
  <Solution name="Hello" path="." frameworkVersion="net8_0">
    <Configuration name="Debug" platform="Any CPU"/>
    <Configuration name="Release" platform="Any CPU"/>

    <Project name="Hello.Core" path="Hello.Core" type="Library">
      <Configuration name="Debug" platform="Any CPU">
        <Options>
          <OutputPath>../../../bin/</OutputPath>   <!-- unified common bin -->
        </Options>
      </Configuration>
      <Configuration name="Release" platform="Any CPU">
        <Options>
          <OutputPath>../../../bin/</OutputPath>
        </Options>
      </Configuration>
    </Project>
  </Solution>
</Prebuild>
```

`pbx --file prebuild.xml` writes `Hello.Core/Hello.Core.csproj` and `Hello.sln`.
`dotnet build Hello.sln -c Release` succeeds; with the `OutputPath` options above
the assembly lands in `./bin`.

---

## 2. Addon-module fragment

Addon modules live under `addon-modules/<Name>/` and contribute one or more
`prebuild*.xml` fragments. A fragment's root is `<Project>` — **no `version`
attribute, no `<Prebuild>` wrapper** — so it is not schema-validated and may use
the full engine vocabulary. The main document picks fragments up with a glob PI:

```xml
<?include file="addon-modules/*/prebuild*.xml" ?>
```

A fragment with a library, its test project, and platform-variant handling
(modeled on `addon-modules/SlipStream`):

```xml
<!-- addon-modules/SlipStream/prebuild.xml — library fragment -->
<Project name="SlipStream.Example" path="addon-modules/SlipStream/Src"
         type="Library" frameworkVersion="net8_0">
  <Configuration name="Debug" platform="Any CPU">
    <Options>
      <OutputPath>../../../bin/</OutputPath>
    </Options>
  </Configuration>
  <Configuration name="Release" platform="Any CPU">
    <Options>
      <OutputPath>../../../bin/</OutputPath>
    </Options>
  </Configuration>

  <!-- NuGet package: flows through prebuild -> csproj -> restore -> common bin -->
  <PackageReference Include="Humanizer.Core" Version="3.0.10"/>

  <Files>
    <Match path="." pattern="*.cs" recurse="false" buildAction="Compile">
      <Exclude name="obj" pattern="obj/**"/>
    </Match>
  </Files>
</Project>
```

```xml
<!-- addon-modules/SlipStream/prebuild-tests.xml — test fragment (NUnit 4) -->
<Project name="SlipStream.Tests" path="addon-modules/SlipStream/Tests" type="Test">
  <Configuration name="Debug" platform="Any CPU">
    <Options><OutputPath>../../../bin/</OutputPath></Options>
  </Configuration>
  <Configuration name="Release" platform="Any CPU">
    <Options><OutputPath>../../../bin/</OutputPath></Options>
  </Configuration>

  <!-- Name-based reference: resolved to a ProjectReference because a project
       with this name exists in the solution -->
  <Reference name="SlipStream.Example"/>

  <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.9.0"/>
  <PackageReference Include="NUnit" Version="4.6.1"/>
  <PackageReference Include="NUnit3TestAdapter" Version="4.6.0"/>

  <Files>
    <Match path="." pattern="*.cs" buildAction="Compile">
      <Exclude name="obj" pattern="obj/**"/>
      <Exclude name="bin" pattern="bin/**"/>
    </Match>
  </Files>
</Project>
```

`type="Test"` is what makes the engine treat a project as a test project (and
what triggers `DefaultTestFixtures` injection, §6). The generated
`SlipStream.Tests.csproj` gets `OutputType Library` plus the three package
references and a `ProjectReference` to `../Src/SlipStream.Example.csproj`;
`dotnet test` discovers the tests.

---

## 3. Modular inclusion layout (the OpenSim pattern)

The OpenSim document keeps ~87 core projects inline and globs every addon module:

```
opensim.pbx/
├── prebuild.xml                  ← main document (versioned, 1.20)
├── addon-modules/
│   ├── SlipStream/
│   │   ├── prebuild.xml          ← fragment (library)
│   │   ├── prebuild-tests.xml    ← fragment (tests)
│   │   ├── Src/…
│   │   └── Tests/…
│   └── <OtherModule>/
│       └── prebuild.xml
└── bin/                          ← unified output (Options/OutputPath target)
```

Main document skeleton:

```xml
<?xml version="1.0" encoding="utf-8"?>
<Prebuild version="1.20" xmlns="http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd">

  <!-- XSD sequence order: PublishProfiles must precede DefaultTestFixtures -->
  <PublishProfiles>
    <Profile name="Release" outputDirectory="bin" trimBinaries="false">
      <IncludeProject name="OpenSim.Server.Grid"/>
      <!-- ... one IncludeProject per distributable Exe ... -->
    </Profile>
  </PublishProfiles>

  <!-- runner stack injected into every type="Test" project (§6) -->
  <DefaultTestFixtures>
    <PackageReference Include="NUnit" Version="4.6.1"/>
    <PackageReference Include="NUnit3TestAdapter" Version="4.6.0"/>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.9.0"/>
  </DefaultTestFixtures>

  <Solution name="OpenSim" path="." frameworkVersion="net8_0">
    <!-- solution-wide configuration defaults: every project inherits these
         unless it declares its own value for the same option -->
    <Configuration name="Debug" platform="Any CPU">
      <Options>
        <OutputPath>../../../bin/</OutputPath>
        <OptimizeCode>false</OptimizeCode>
        <DebugInformation>true</DebugInformation>
      </Options>
    </Configuration>
    <Configuration name="Release" platform="Any CPU">
      <Options>
        <OutputPath>../../../bin/</OutputPath>
        <OptimizeCode>true</OptimizeCode>
        <DebugInformation>true</DebugInformation>
      </Options>
    </Configuration>

    <!-- core projects ... -->
    <Project name="OpenSim.Framework" path="OpenSim/Framework" type="Library">
      <Configuration name="Debug" platform="Any CPU"/>
      <!-- ... -->
    </Project>

    <!-- glob include: every addon module's fragments join this solution -->
    <?include file="addon-modules/*/prebuild*.xml" ?>
  </Solution>
</Prebuild>
```

Include placement rules that matter:

- A PI include **inside `<Solution>`** merges fragment projects *into that
  solution*. A PI include directly under `<Prebuild>` (outside any solution)
  puts fragment projects into an implicit `Default` solution — which will get
  its own `Default.sln`. Keep includes inside the solution element.
- Include paths are relative to the **including document's directory**.
- The glob `addon-modules/*/prebuild*.xml` matches one directory level; each
  matched file is parsed as a fragment.

---

## 4. A document exercising every construct

One versioned document using every schema-declared construct that has engine
behavior (inert attributes are included where they aid readability, marked as
such). This is the "kitchen sink" — validated to pass schema validation and to
generate:

```xml
<?xml version="1.0" encoding="utf-8"?>
<Prebuild version="1.20" xmlns="http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd">

  <!-- §13: publish profile (XSD sequence: PublishProfiles before DefaultTestFixtures) -->
  <PublishProfiles>
    <Profile name="Release" outputDirectory="bin/Release"
             excludeGlobs="*.pdb;*.log" trimBinaries="false"
             configuration="Release">
      <IncludeProject name="KitchenSink.App"/>
      <ConfigAnchor source="appsettings.json" target="appsettings.Release.json"/>
    </Profile>
  </PublishProfiles>

  <!-- §12: injected into every type="Test" project -->
  <DefaultTestFixtures>
    <PackageReference Include="NUnit" Version="4.6.1"/>
  </DefaultTestFixtures>

  <Solution name="KitchenSink" path="." frameworkVersion="net8_0">

    <!-- solution-wide option defaults (§4/§6): per-option, projects override -->
    <Configuration name="Debug" platform="Any CPU">
      <Options>
        <OutputPath>../../../bin/</OutputPath>
        <SuppressWarnings>1234</SuppressWarnings>
        <CompilerDefines>SOLUTION_WIDE</CompilerDefines>
      </Options>
    </Configuration>

    <Project name="KitchenSink.App" path="KitchenSink.App" type="Exe">
      <Configuration name="Debug" platform="Any CPU">
        <Options>
          <OutputPath>../../../bin/</OutputPath>
          <AllowUnsafe>true</AllowUnsafe>
          <WarningsAsErrors>false</WarningsAsErrors>
          <WarningLevel>4</WarningLevel>
          <DebugInformation>true</DebugInformation>
          <CheckUnderflowOverflow>false</CheckUnderflowOverflow>
          <CompilerDefines>APP_ONLY</CompilerDefines>
        </Options>
      </Configuration>

      <!-- XSD sequence: ReferencePath must precede Reference elements -->
      <ReferencePath>../../../bin/</ReferencePath>

      <!-- name-only reference → ProjectReference (project exists in solution) -->
      <Reference name="KitchenSink.Core"/>

      <!-- name-only reference resolved against <ReferencePath> dirs, else root bin -->
      <Reference name="Nini"/>

      <!-- platform-variant assembly shipped as {name}.dll.linux/.win (§9) -->
      <Reference name="System.Drawing.Common" platformVariants="true"/>

      <PackageReference Include="Humanizer.Core" Version="2.14.1"/>

      <Files>
        <!-- standard compile match: skipped by design (SDK implicit globbing) -->
        <Match path="." pattern="*.cs" buildAction="Compile"/>
        <!-- content copied to the unified bin, preserving subdirectory layout -->
        <Match path="." pattern="data/*.json" buildAction="Content"
               copyToOutput="PreserveNewest" preservePath="true"/>
        <!-- embedded resource, recursive -->
        <Match path="Resources" pattern="*.resx" buildAction="EmbeddedResource"
               recurse="true"/>
      </Files>
    </Project>

    <Project name="KitchenSink.Core" path="KitchenSink.Core" type="Library">
      <Configuration name="Debug" platform="Any CPU">
        <Options><OutputPath>../../../bin/</OutputPath></Options>
      </Configuration>
    </Project>
  </Solution>
</Prebuild>
```

What this produces (verified behavior):

- `KitchenSink.App.csproj`: main group (`TargetFramework net8.0`,
  `OutputType Exe`, `OutputPath/OutDir/PublishDir bin/`, baseline `NoWarn`);
  a `Debug`-conditioned group with the resolved options (`AllowUnsafeBlocks`,
  `Optimize`, `WarningLevel`, `NoWarn` = baseline ∪ {1234},
  `DefineConstants = $(DefineConstants);APP_ONLY` — note the document value is
  *appended*, solution-level `SOLUTION_WIDE` is not automatically included
  unless the project leaves the option unset);
  `<ProjectReference>` to the core project; `<Reference>` for Nini with
  HintPath; OS-conditional reference groups for System.Drawing.Common plus the
  `CopyPlatformVariantAssemblies` target.
- `KitchenSink.sln`: two projects, GUIDs = MD5(name), configurations from the
  document's `<Configuration>` union.

---

## 5. Platform variants

Two declaration styles — the shorthand preset and the explicit taxonomy
(§9 of the reference). Explicit `<Variant>` children are passed through
**verbatim**, so any condition expression the document wants works:

```xml
<Project name="Variant.User" path="Variant.User" type="Library">
  <Configuration name="Debug" platform="Any CPU"/>

  <!-- shorthand: {name}.dll.linux (Linux+macOS) / {name}.dll.win (Windows) -->
  <Reference name="System.Drawing.Common" platformVariants="true"/>

  <!-- explicit: document controls the taxonomy entirely -->
  <Reference name="Native.Interop">
    <Variant condition="$([MSBuild]::IsOSPlatform('Linux'))"   file="native.dll.linux"/>
    <Variant condition="$([MSBuild]::IsOSPlatform('Windows'))"  file="native.dll.win"/>
    <Variant condition="$([MSBuild]::IsOSPlatform('OSX'))"       file="native.dll.osx"/>
  </Reference>
</Project>
```

Engine contract:

- Each variant becomes `<ItemGroup Condition="{condition}"><Reference
  Include="{name}">` with HintPath when the variant file exists at generation
  time (resolution: `path` → `<ReferencePath>` → solution-root `bin/`).
- The generated csproj gets a `CopyPlatformVariantAssemblies` target
  (`AfterTargets="Build"`) copying variant → plain name into the common bin,
  OS-conditioned. No external `cp` step needed.
- Explicit variants win; the shorthand preset is never consulted for a
  reference that declares `<Variant>` children.

---

## 6. Test projects with DefaultTestFixtures

Test projects need three things from the document: `type="Test"` (the only
test-project signal), the runner stack packages, and (optionally) a
document-level guarantee via `DefaultTestFixtures` (§12):

```xml
<Prebuild version="1.20" xmlns="http://dnpb.sourceforge.net/schemas/prebuild-1.20.xsd">
  <DefaultTestFixtures>
    <PackageReference Include="NUnit" Version="4.6.1"/>
    <PackageReference Include="NUnit3TestAdapter" Version="4.6.0"/>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.9.0"/>
  </DefaultTestFixtures>

  <Solution name="Tests" path="." frameworkVersion="net8_0">
    <Configuration name="Debug" platform="Any CPU"/>

    <Project name="OpenSim.Tests.Common" path="OpenSim/Tests/Common" type="Test">
      <Configuration name="Debug" platform="Any CPU">
        <Options><OutputPath>../../../bin/</OutputPath></Options>
      </Configuration>
      <Reference name="OpenSim.Framework"/>
      <Reference name="OpenSim.Region.Framework"/>
    </Project>

    <Project name="NUnit.Sample.Tests" path="addon-modules/SlipStream/Tests" type="Test">
      <Configuration name="Debug" platform="Any CPU">
        <Options><OutputPath>../../../bin/</OutputPath></Options>
      </Configuration>
      <Reference name="SlipStream.Example"/>
      <!-- explicit packages de-duplicate against DefaultTestFixtures injection -->
      <PackageReference Include="NUnit" Version="4.6.1"/>
    </Project>
  </Solution>
</Prebuild>
```

Both projects receive the three fixture packages (injected, de-duped).
`dotnet test <project>.csproj -c Release` discovers and runs them. This is the
template for resurrecting the OpenSim core test suite project-by-project: each
resurrected test project is either uncommented in the main document or added
as a fragment — the vocabulary is identical.

---

## 7. Publish profiles

```xml
<PublishProfiles>
  <!-- trimmed single-file for a Linux RID -->
  <Profile name="LinuxSingle" outputDirectory="dist/linux"
           selfContained="true" runtimeIdentifier="linux-x64"
           singleFile="true" trimBinaries="false"
           excludeGlobs="*.pdb" configuration="Release">
    <IncludeProject name="OpenSim.Server.Grid"/>
    <ConfigAnchor source="bin/OpenSim.Server.Grid.dll.config"
                  target="dist/linux/grid.config"/>
  </Profile>

  <!-- plain copy profile: no publish properties, just output shaping -->
  <Profile name="Release" outputDirectory="bin">
    <IncludeProject name="OpenSim.Server.Grid"/>
  </Profile>
</PublishProfiles>
```

Profiles are plain data: generation emits the profile's property group into the
included projects' csproj files, and the CLI applies post-publish shaping.

```bash
# normal generation (publish properties absent from csproj)
pbx --file prebuild.xml

# generation with profile properties + dotnet publish + post-shaping
pbx --file prebuild.xml /publish --profile LinuxSingle
```

Behavior contract (TASK-018): an unknown profile name is a **hard error** listing
available profiles; `selfContained="true"` without a `runtimeIdentifier` warns
early; the profile property group is conditioned on `configuration` when
declared; `excludeGlobs` and `ConfigAnchor` are applied to the published tree
by the CLI post-publish step. See [PublishDoc.md](PublishDoc.md).

---

## 8. Reverse engineering (sync)

Pbx can derive document fragments from existing csproj/sln files — useful when
adopting Pbx into a tree that already builds:

```bash
# sync one project into (or create) a local prebuild.xml
pbx /csproj path/to/Project.csproj

# sync every project in a solution into a master document
pbx /sln path/to/Solution.sln /file master-prebuild.xml
```

What the reverse mapper writes (from `Generator.BuildProjectXml` /
`ReflectSolutionIdentity`):

- `<Project name type>` — `type` derived from project data only:
  `Test` when the csproj has a `Microsoft.NET.Test.Sdk` PackageReference or
  `IsTestProject=true`; `WinExe`/`Exe` from `OutputType`; else `Library`.
- `<Configuration name="Debug" platform="Any CPU">` with `<Options>` emitted
  **only for options actually present** in the source (`OutputPath`,
  `AllowUnsafe`) — absence stays distinguishable from an explicit value.
- References: `<Reference name path>` for HintPath references,
  `<Reference name>` for ProjectReferences, `<PackageReference Include Version>`
  for packages.
- `<Files>`: compile `Remove` globs become an excluding `<Match>`; content
  copy semantics become `copyToOutput` matches.
- `pbx /sln` additionally mirrors the solution name and framework token
  (`net8.0` → `frameworkVersion="net8_0"`, the exact inverse of the forward
  mapping) onto the `<Solution>` element.

The result is a document that round-trips: `pbx --file` regenerates the same
projects.

---

## 9. Recipes

### Unified common-bin output (all assemblies in `./bin`)

Per project, per configuration:

```xml
<Options><OutputPath>../../../bin/</OutputPath></Options>
```

The engine mirrors the value into both `OutputPath` and `OutDir` so the main
group's `bin/` default cannot win (decision-004). Adjust the `../` depth to the
project's distance from the repo root.

### Compile-excluding a subtree without touching it

```xml
<Files>
  <Match path="." pattern="*" buildAction="Compile">
    <Exclude name="legacy" pattern="legacy/**"/>
    <Exclude name="badfile" pattern="Bad.cs"/>   <!-- bare name: file + children -->
  </Match>
</Files>
```

Excludes become `<Compile Remove>` globs scoped to the Match path. The engine
already removes `Tests/**`, `bin/**`, `obj/**`, `**/AssemblyInfo.cs` and every
sibling sub-project directory automatically — you only add project-specific
exclusions.

### OS-conditional source inclusion (fragment vocabulary)

```xml
<!-- fragment only: Match@os is not schema-declared -->
<Match path="WinOnly" pattern="*.cs" os="windows" buildAction="Compile"/>
<Match path="LinuxOnly" pattern="*.cs" os="linux" buildAction="Compile"/>
```

Emits OS-conditional `<ItemGroup>`s. In a versioned main document this
vocabulary is unavailable — use platform `<Variant>` references or fragment
modules instead.

### Cross-boundary compilation (sibling tree sources into this project)

```xml
<!-- path starting with .. produces an explicit Compile item -->
<Match path="../Shared.Resources" pattern="*.cs" buildAction="Compile"/>
```

Standard in-tree compile matches are skipped by design (SDK implicit globbing);
cross-boundary matches are the exception that gets an explicit item.

### Content files copied to the common bin, layout preserved

```xml
<Match path="." pattern="config/*.xml" buildAction="Content"
       copyToOutput="PreserveNewest" preservePath="true"/>
```

`preservePath` shapes `TargetPath` as
`%(RecursiveDir)%(Filename)%(Extension)`; `linkPath="subdir"` prefixes it.

---

## 10. Common pitfalls

| Pitfall | Reality |
| :--- | :--- |
| Include path resolves from cwd | Include paths resolve from the **including document's directory**. Move a fragment → its relative includes/`Match path` move with it. |
| `<Include>` element in a versioned document | Schema-invalid (not declared in the XSD). Use the `<?include ?>` PI in versioned documents; the element form only works in fragments. |
| `<File>` after `<Match>` in `<Files>` | XSD sequence order: all `<File>` elements must precede all `<Match>` elements. |
| `<DefaultTestFixtures>` before `<PublishProfiles>` | XSD sequence order: `<PublishProfiles>` must precede `<DefaultTestFixtures>`. |
| Missing `<Configuration>` in a project | The XSD requires `Configuration+` inside every `<Project>` of a versioned document (parser doesn't, fragments don't). |
| `<ReferencePath>` after `<Reference>` | XSD sequence order inside `<Project>`: `Author?`, `Description?`, `Configuration+`, `ReferencePath*`, `Reference*`, `ProjectReference*`, `PackageReference*`, `Files?` — in that order. |
| Lowercase `include=`/`version=` on `<PackageReference>` | Attribute lookup is case-sensitive: the engine reads `Include`/`Version`. Lowercase yields an empty package id. |
| `Project@frameworkVersion="net8_0"` | Inert — and schema-invalid in versioned documents (the enum only has legacy `v2_0`…`v4_5_1` tokens). TargetFramework comes from `Solution@frameworkVersion` only. |
| `<ProjectReference>` element | Inert. Use `<Reference name="OtherProject"/>`; the engine emits the real ProjectReference. |
| `Match@link="true"` attribute | Inert. Links are expressed with a `<Link>` **child element** — which is fragment-only vocabulary. |
| Expecting `Options/OutputType` to override silently | Unrecognized values warn and fall back; recognized values (`Exe/WinExe/Library/Module/Test`) are normalized. |
| Hand-editing generated `.csproj`/`.sln` | Never — generated output is rewritten on every `pbx` run. Fix the document or the engine. |
| Publishing with a typo'd profile name | Hard error listing available profiles (by design, TASK-018). |
| `--dev` mode NoWarn surprises | In `--dev` the baseline suppression list is omitted entirely; document `SuppressWarnings` values stand alone. |


---

## 11. Schema 1.21 full vocabulary

Schema 1.21 (the contract version — what `pbx` writes into new documents)
promotes the four formerly fragment-only constructs to first-class vocabulary
and models five legacy options. Everything below was verified against the live
`pbx` binary: generation completes with **zero warnings**.

Layout:

```
.
├── prebuild.xml                  ← main document (version 1.21)
├── frag/
│   ├── prebuild.xml              ← included fragment (version 1.21)
│   └── F.cs
├── Src/app.cs
└── data/sample.json
```

Main document — the `<Include>` **element** form (1.21-first-class), the five
modeled options, `Match@os`, a `<Link>` child element, and `<Assets>`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<Prebuild version="1.21" xmlns="http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd">
  <Include file="frag/prebuild.xml" />
  <Solution name="Demo" path="." frameworkVersion="net8_0">
    <Configuration name="Debug" platform="Any CPU" />
    <Project name="Demo.App" path="." type="Library">
      <Configuration name="Debug" platform="Any CPU">
        <Options>
          <PreBuildEvent>echo pre-building $(MSBuildProjectName)</PreBuildEvent>
          <PostBuildEvent>echo post-building $(MSBuildProjectName)</PostBuildEvent>
          <GenerateDocumentation>true</GenerateDocumentation>
          <XmlDocFile>bin/Demo.App.xml</XmlDocFile>
        </Options>
      </Configuration>
      <Files>
        <Match path="Src" pattern="*.cs" buildAction="Compile" os="linux" />
        <Match path="data" pattern="*.json" buildAction="Content" copyToOutput="PreserveNewest">
          <Link>virtual/sample-data.json</Link>
        </Match>
      </Files>
      <Assets>
        <Include source="data/sample.json" destination="assets/sample.json" />
      </Assets>
    </Project>
  </Solution>
</Prebuild>
```

Included fragment (identical rules apply at every level):

```xml
<?xml version="1.0" encoding="utf-8"?>
<Prebuild version="1.21" xmlns="http://dnpb.sourceforge.net/schemas/prebuild-1.21.xsd">
  <Solution name="Frag" path="." frameworkVersion="net8_0">
    <Configuration name="Debug" platform="Any CPU" />
    <Project name="FragLib" path="." type="Library">
      <Configuration name="Debug" platform="Any CPU" />
      <Files><Match path="." pattern="*.cs" buildAction="Compile" /></Files>
    </Project>
  </Solution>
</Prebuild>
```

What the engine emits for the 1.21-only constructs:

| Construct | Emitted output |
| :--- | :--- |
| `<Include file="…"/>` element | Merged fragment projects (schema-declared in 1.21; PI form still works everywhere) |
| `Match@os="linux"` | `<ItemGroup Condition="$([MSBuild]::IsOSPlatform('Linux'))">` — aliases `win`/`unix`/`macos`/`darwin` normalize; unknown tokens warn and stay unconditional |
| `<Link>` child of `<Match>` | `Link="virtual/sample-data.json"` item metadata |
| `<Assets><Include …/></Assets>` | `Content` items with `CopyToOutputDirectory`/`CopyToPublishDirectory` + `Link={destination}` |
| `PreBuildEvent`/`PostBuildEvent` | Verbatim SDK-style MSBuild properties |
| `GenerateDocumentation`/`XmlDocFile` | `GenerateDocumentationFile` / `DocumentationFile` properties |
| `KeyFile` | `SignAssembly` + `AssemblyOriginatorKeyFile` |

Migrating an existing 1.20 document:

```console
$ pbx /migrate prebuild.xml --to 1.21
```

The rewrite swaps the root `version` attribute and every
`prebuild-1.20.xsd` namespace URI for 1.21. A `--to` value with no embedded
schema is rejected **before** the file is touched.

> **Gotcha:** `Match@os`, `<Link>` children, `<Assets>`, and the `<Include>`
> element are 1.21 vocabulary. Using any of them in a `version="1.20"`
> document fails content validation ("The 'os' attribute is not declared", etc.).
> Either migrate (`pbx /migrate --to 1.21`) or keep the construct in a
> fragment-mode document (fragments are never schema-validated).
