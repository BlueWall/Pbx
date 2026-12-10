# Pbx Documentation Index

| Document | Audience | Contents |
| :--- | :--- | :--- |
| [PrebuildSchemaReference.md](PrebuildSchemaReference.md) | Document authors | Full verbose reference of the prebuild.xml vocabulary (schema 1.20): every element and attribute, schema defaults, engine behavior, MSBuild mapping, validation rules, warning catalog, fragment-only vocabulary |
| [PrebuildExamples.md](PrebuildExamples.md) | Document authors | Comprehensive annotated examples: minimal document, addon-module fragments, modular inclusion layout, kitchen-sink document, platform variants, test projects, publish profiles, reverse engineering, recipes, pitfalls |
| [Pbx.Cli.md](Pbx.Cli.md) | Users | Command-line interface reference: all commands and flags, build modes |
| [PublishDoc.md](PublishDoc.md) | Users | Publish profile engine: profile attributes, include projects, config anchors, CLI publish flow |
| [Pbx.Core.md](Pbx.Core.md) | Library consumers | Pbx.Core API reference: Parser, Generator, model classes |
| [../TESTING.md](../TESTING.md) | Contributors | Running the test suite, testbed conventions |
| [../README.md](../README.md) | Everyone | Project overview and quick start |

## Quick orientation for writing a prebuild.xml

1. Read [PrebuildSchemaReference.md](PrebuildSchemaReference.md) §1–§2 (document
   modes, includes) — these determine what the schema will let you write.
2. Copy the closest example from
   [PrebuildExamples.md](PrebuildExamples.md) and adapt.
3. Run `pbx --file prebuild.xml` and read the warnings — the warning catalog
   (§16 of the reference) explains each one.
4. Never hand-edit generated `.csproj`/`.sln` output; change the document.