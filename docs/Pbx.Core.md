# Pbx.Core API Reference Reference Manual

**Pbx.Core** is the underlying library for the **Pbx** system, responsible for parsing XML definitions and generating SDK-style project and solution files.

## Namespace Overview

| Namespace | Description |
| :--- | :--- |
| `Pbx.Core` | Core classes for parsing and project generation. |
| `Pbx.Core.Model` | Data structures representing the `prebuild.xml` definition. |

## Core Classes

### 1. `Pbx.Core.Parser`
Responsible for loading and parsing the XML definition file.

- **`Parse(string filePath, bool isInclude = false)`**:
  - Main entry point for parsing. 
  - Handles recursion via `<Include file="..." />` or `<?include file="..." ?>`.
  - Supports globbing in `<?include file="**/*.xml" ?>`.
  - Detection of circular inclusions and missing files.

### 2. `Pbx.Core.Generator`
The engine that builds project and solution files.

- **`Generate(PrebuildDefinition definition)`**:
  - Generates `.csproj` files for all projects in the definition.
  - Generates `.sln` files for all solutions.
  
- **`Clean(string rootPath)`**:
  - Recursively removes all `.csproj` and `.sln` files starting from the specified root directory.

- **`SyncToXml(string csprojPath, string targetXmlPath)`**:
  - Extracts metadata from a `.csproj` file and updates the corresponding `<Project>` node in the target XML.
  - If the project does not exist in the XML, it is added to the first `<Solution>` block.

- **`SyncSolution(string slnPath, string targetXmlPath)`**:
  - Iterates through all projects in a solution file and syncs them to the target XML.

### 3. `Pbx.Core.Model`
A hierarchical set of classes used by the `Parser` to hold the structure of the `prebuild.xml`.

- **`PrebuildDefinition`**: Root node containing a list of `SolutionDefinition`.
- **`SolutionDefinition`**: Contains a list of `ProjectDefinition`.
- **`ProjectDefinition`**: Contains configuration, references, and matched files.
- **`MatchDefinition`**: Defines a set of files to include in a project based on patterns, build actions, and OS conditions.

---

## Configuration Properties in `Generator`

- **`DevMode` (bool)**:
  - Default: `false`.
  - If `true`, the `NoWarn` property is omitted from generated projects.
  
- **`StrictMode` (bool)**:
  - Default: `false`.
  - If `true`, the `TreatWarningsAsErrors` property is set to `true` in generated projects.

- **`DefaultNoWarn` (string)**:
  - A predefined string of suppressed warning codes (e.g., `1591;0162;SYSLIB0011`).

---

## Example Programmatic Usage

The following example shows how to use `Pbx.Core` to generate project files manually:

```csharp
using Pbx.Core;
using Pbx.Core.Model;

// 1. Initialize the parser and load the definition
var parser = new Parser();
PrebuildDefinition definition = parser.Parse("prebuild.xml");

// 2. Initialize the generator with a root directory
var generator = new Generator(Directory.GetCurrentDirectory());

// 3. Set custom build options (optional)
generator.DevMode = true;
generator.StrictMode = false;

// 4. Clean existing files (optional)
generator.Clean(Directory.GetCurrentDirectory());

// 5. Generate all projects and solutions
generator.Generate(definition);
```

### Syncing a Project Back to XML:
```csharp
var generator = new Generator(Directory.GetCurrentDirectory());
generator.SyncToXml("MyProject/MyProject.csproj", "master.xml");
```
