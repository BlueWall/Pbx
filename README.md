# Pbx.Core: The Modern Prebuild Engine for .NET

**Pbx.Core** is a high-performance, modern replacement for the legacy `Prebuild.exe` utility used within the OpenSimulator ecosystem and other .NET-based projects. 

Built on **.NET 8** (and runs on any .NET 8+ runtime via roll-forward), Pbx.Core provides a robust, XML-driven mechanism for managing complex project dependencies, file inclusions, and build-time distribution profiles. It is designed to handle the intricate requirements of large-scale, multi-project environments where managing mass-scale file assets and cross-project references is critical.

## 🚀 Why Pbx.Core?

Legacy prebuild tools often struggle with modern .NET complexities, such as recursive includes, massive file collections, and cross-platform compatibility. Pbx.Core solves these challenges by offering:

*   **Reverse Engineering**: Automatically generate `.prebuild.xml` files by analyzing existing `.csproj` file structures.
*   **Publish Profile Generation**: Easily create and manage deployment-ready publish profiles.
*   **Extensible Architecture**: Designed with a modular engine that allows for future-proofing and custom logic extensions.
*   **Powerful Pattern Matching**: Robust support for **globbing** and file-pattern matching, allowing you to define large-scale file sets (assets, binaries, scripts) with minimal configuration.
*   **Structured Deployment**: Robust support for **Publish Profiles**, enabling clean, automated distribution of trimmed binaries, excluded files, and organized output directories.
*   **Schema-Validated**: Uses XSD schema validation to ensure your prebuild configurations are structurally sound and error-free before the build process ever begins.
*   **Cross-Platform**: Designed to run seamlessly on Windows, Linux, and macOS, making it ideal for modern CI/CD pipelines.

## 🛠️ Key Features

*   **Recursive Includes**: Seamlessly merge multiple `.prebuild.xml` files into a single, unified build definition.
*   **Project & Package References**: Native support for parsing standard `.csproj` style references and package dependencies.
*   **Flexible File Scoping**: Easily manage assets and binaries via `<Match>` elements with support for recursion and exclusion patterns.
*   **Asset Orchestration**: Precise control over source-to-destination mapping for assets and binaries during the build process.

## 📦 Getting Started

### Prerequisites
*   **.NET 8+ SDK** or Runtime (the built `pbx` tool rolls forward to any installed .NET 8+ major runtime)

### Running via CLI
The project includes a CLI interface (`Pbx.Cli`) that can be integrated into your build scripts or CI/CD pipelines.

```bash
# Build the Pbx.Cli tool
dotnet build Pbx.Cli/Pbx.Cli.csproj

# Execute a prebuild on a specific configuration
dotnet run --project Pbx.Cli/Pbx.Cli.csproj --path path/to/your/prebuild.xml --profile Release
```

## 📖 Project Structure

*   `Pbx.Core`: The core parsing and generation engine.
*   `Pbx.Cli`: The command-line interface for end-users and automation.
*   `Pbx.Core.Tests`: A comprehensive xUnit test suite ensuring parser reliability and schema compliance.
*   `Pbx.Oracle`: The oracle testbed — a hand-written ground-truth solution plus `cycle.sh`, the end-to-end reverse→forward fidelity gate that verifies the Pbx round trip against real .NET-standards projects.

## 📚 Documentation

Full documentation lives in [`docs/`](docs/README.md):

*   **[prebuild.xml Schema Reference](docs/PrebuildSchemaReference.md)** — every element and attribute of the prebuild vocabulary (schema 1.20–1.21): defaults, engine behavior, MSBuild mapping, validation rules, warning catalog.
*   **[Comprehensive Examples](docs/PrebuildExamples.md)** — annotated examples for every construct: minimal document, addon-module fragments, modular inclusion layout, platform variants, test projects, publish profiles, reverse engineering, recipes, pitfalls.
*   **[CLI Reference](docs/Pbx.Cli.md)** · **[Publish Profiles](docs/PublishDoc.md)** · **[Core API](docs/Pbx.Core.md)** · **[Testing](TESTING.md)**

## 📦 Installation

Three supported distribution paths — pick one:

1. **.NET global tool** (recommended): `dotnet tool install --global --add-source <feed> Pbx`, then `pbx /file prebuild.xml` from anywhere.
2. **Self-contained single-file binary**: download `pbx-<rid>` from a release (linux-x64, linux-arm64, osx-x64, osx-arm64, win-x64), verify against `SHA256SUMS`, place on `PATH`. No .NET installation required.
3. **In-tree OpenSim integration** (the legacy `Prebuild.dll` model): copy the framework-dependent publish output (`pbx.dll` + `pbx` shim) into the OpenSim repository's `bin/` directory and invoke it exactly as the legacy flow invoked `dotnet bin/prebuild.dll`:
   ```sh
   ./release.sh place /path/to/opensim   # copies the framework-dependent set
   .\release.bat place C:\path\to\opensim   # Windows: same, framework-dependent set
   dotnet bin/pbx.dll /file prebuild.xml /target vs2022 /targetframework net8_0
   # or via the shim:
   ./bin/pbx /file prebuild.xml
   ```

See `release.sh` (Windows: `release.bat`) to build all distribution artifacts locally.

### Shell completion

Bash and zsh completion for all verbs and flags ships in [`contrib/completion/`](contrib/completion):

```bash
# bash
mkdir -p ~/.local/share/bash-completion/completions
cp contrib/completion/pbx.bash ~/.local/share/bash-completion/completions/pbx

# zsh
mkdir -p ~/.zsh/completions && cp contrib/completion/_pbx ~/.zsh/completions/_pbx
```

## ⚖️ License

Apache License 2.0 — see [LICENSE](LICENSE). The embedded `prebuild-1.20.xsd` / `prebuild-1.21.xsd` schema files retain their original BSD-style attribution header (DNP Prebuild lineage); Apache-2.0 permits their redistribution under these terms.

---
*Part of the continuous evolution of the OpenSimulator and Indigo ecosystem.*
