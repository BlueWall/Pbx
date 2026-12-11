# Pbx.Cli User Documentation

**Pbx.Cli** is a command-line interface for the **Pbx** system, designed to generate SDK-style .NET project files (`.csproj`) and solutions (`.sln`) from a central XML definition. It is a modernized alternative to the classic Prebuild tool.

## Installation and Building

To build the `pbx` binary from source:

1. Ensure you have the .NET 8.0+ SDK installed (the published `pbx` runs on any .NET 8+ runtime).
2. Run the build script:
   ```bash
   ./build_pbx.sh        # Linux/macOS -> ./pbx
   .\build_pbx.bat       # Windows -> .\pbx.exe
   ```
3. The binary `pbx` (`pbx.exe` on Windows) will be generated in the root directory.

## Core Commands

### 1. Generating Projects and Solutions
The primary mode of operation. It parses a `prebuild.xml` file and generates all defined projects and the solution.

```bash
# Basic usage (defaults to vs2022)
pbx /file prebuild.xml

# Specify a target MSBuild version
pbx /file prebuild.xml /target vs2022

# Using a specific publish profile
pbx /file prebuild.xml /publish --profile Release
```

### 2. Syncing Projects back to XML
If you make changes to a `.csproj` file in an IDE, you can sync those changes (references, output paths, etc.) back into the `prebuild.xml`.

```bash
# Sync as a module (looks for local prebuild.xml or creates one)
pbx /csproj MyProject/MyProject.csproj

# Sync to a master file (bypasses local discovery)
pbx /csproj MyProject/MyProject.csproj --core /file master.xml
```

### 3. Syncing Solutions
Syncs all projects contained within a solution back into an XML file.

```bash
pbx /sln MySolution.sln /file master.xml
```

### 4. Cleaning the Workspace
Recursively deletes all `.csproj` and `.sln` files from the current directory and subdirectories.

```bash
# Prompted clean
pbx /clean

# Automatic clean (no prompt)
pbx /clean auto
```

---

## Command-Line Options

| Option | Shorthand | Description |
| :--- | :--- | :--- |
| `/file <path>` | `--file` | Path to the source `prebuild.xml` file. Defaults to `prebuild.xml` in current dir. |
| `/csproj <path>` | `--csproj` | Path to a `.csproj` file to sync from. |
| `/sln <path>` | `--sln` | Path to a `.sln` file to sync from. |
| `/target <v>` | `--target` | Specifies the MSBuild target version (e.g., `vs2022`). |
| `/publish` | `--publish` | Specifies a publish profile. Use `--profile <type>` after this. |
| `/core` | `--core` | Forces sync to use the master XML specified by `/file` instead of local discovery. |
| `/clean` | `--clean` | Deletes generated `.csproj` and `.sln` files recursively. |
| `/dev` | `--dev` | **Developer Mode**: Disables the default warning suppression list. |
| `/strict` | `--strict` | **Strict Mode**: Enables `TreatWarningsAsErrors` in generated projects. |
| `/tui` | `--tui` | Launches the interactive TUI (Initialization placeholder). |
| `/?` | `--help` | Shows the help message and usage instructions. |

---

## Build Modes

### Default Mode
By default, `Pbx` includes a standard list of suppressed warnings (e.g., `1591`, `0162`, `SYSLIB0011`) suitable for large projects like OpenSim.

### Developer Mode (`--dev`)
When running with `--dev`, the warning suppression list is omitted. This is useful for developers who want to see all warnings during development.

### Strict Mode (`--strict`)
When running with `--strict`, the `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` property is added to all generated projects. If any warnings are present, the build will fail.

---

## Examples

### Generating from a Master XML
```bash
./pbx /file OpenSim.xml /target vs2022 --strict
```

### Cleaning and Re-generating
```bash
./pbx /clean auto
./pbx /file prebuild.xml --dev
```
