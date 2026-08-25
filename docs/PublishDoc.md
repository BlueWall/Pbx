# Dynamic XML-Driven Publishing Model Engine Documentation

## Overview

The Dynamic XML-Driven Publishing Model Engine in pbx enables users to define custom distribution shapes through file-driven publishing profiles. This engine supports pluggable, XML-based configuration that allows for flexible publishing workflows while maintaining strict isolation from core project files.

## Architecture

### Data Models

The engine uses three primary data models that match the `prebuild-1.20.xsd` schema:

#### ConfigAnchor.cs
```csharp
public class ConfigAnchor
{
    public string Source { get; set; }
    public string Target { get; set; }
}
```

#### IncludeProject.cs
```csharp
public class IncludeProject
{
    public string Name { get; set; }
}
```

#### PublishProfile.cs
```csharp
public class PublishProfile
{
    public string Name { get; set; }
    public string OutputDirectory { get; set; }
    public string ExcludeGlobs { get; set; }
    public bool TrimBinaries { get; set; }
    public List<IncludeProject> IncludeProjects { get; set; } = new();
    public List<ConfigAnchor> ConfigAnchors { get; set; } = new();
}
```

## Configuration Syntax

### Prebuild XML Structure

```xml
<?xml version="1.0" encoding="utf-8"?>
<Prebuild version="1.20" xmlns="http://dnpb.sourceforge.net/schemas/prebuild-1.10.xsd">
  <PublishProfiles>
    <Profile name="Release" outputDirectory="bin/Release" excludeGlobs="*.pdb;*.xml" trimBinaries="true">
      <IncludeProject name="MyApp" />
      <IncludeProject name="MyLibrary" />
      <ConfigAnchor source="appsettings.json" target="appsettings.Release.json" />
    </Profile>
    <Profile name="Debug" outputDirectory="bin/Debug" trimBinaries="false">
      <IncludeProject name="MyApp" />
      <ConfigAnchor source="appsettings.json" target="appsettings.Debug.json" />
    </Profile>
  </PublishProfiles>
  
  <Solution name="Default">
    <Project name="MyApp" path=".">
      <PackageReference Include="Microsoft.NET.Sdk" Version="8.0.100" />
    </Project>
  </Solution>
</Prebuild>
```

### Profile Attributes

| Attribute | Description | Required |
|-----------|-------------|----------|
| `name` | Unique identifier for the profile | Yes |
| `outputDirectory` | Output directory for generated artifacts | No |
| `excludeGlobs` | Semicolon-separated list of files to exclude | No |
| `trimBinaries` | Enable binary trimming optimization | No |

### Child Elements

#### IncludeProject
```xml
<IncludeProject name="ProjectName" />
```
- Specifies which projects should be included in the publishing profile

#### ConfigAnchor
```xml
<ConfigAnchor source="sourcePath" target="targetPath" />
```
- Maps configuration files from source to target locations during publishing

## Usage Examples

### Basic Release Profile
```xml
<Profile name="Release" outputDirectory="bin/Release" trimBinaries="true">
  <IncludeProject name="MyApplication" />
  <ConfigAnchor source="appsettings.json" target="appsettings.Release.json" />
</Profile>
```

### Multi-Project Profile with Exclusions
```xml
<Profile name="Production" outputDirectory="dist/prod" excludeGlobs="*.pdb;*.xml;*.log" trimBinaries="true">
  <IncludeProject name="WebApp" />
  <IncludeProject name="ApiService" />
  <IncludeProject name="SharedLibrary" />
  <ConfigAnchor source="appsettings.json" target="appsettings.Production.json" />
</Profile>
```

### Debug Profile with Custom Configuration
```xml
<Profile name="Debug" outputDirectory="bin/Debug" trimBinaries="false">
  <IncludeProject name="MyApplication" />
  <ConfigAnchor source="appsettings.json" target="appsettings.Debug.json" />
  <ConfigAnchor source="secrets.json" target="secrets.debug.json" />
</Profile>
```

## Command Line Interface

### Publishing with Profile
```bash
# Generate using a specific publish profile
pbx /publish --profile Release

# Generate using default behavior (no profile)
pbx
```

## Implementation Details

### Parser Integration
The parser automatically detects and processes `PublishProfiles` elements, mapping:
- Profile attributes to corresponding properties
- Child `<IncludeProject>` elements to `IncludeProjects` list
- Child `<ConfigAnchor>` elements to `ConfigAnchors` list

### Generator Logic
When processing publish profiles, the generator:
1. Locates target projects matching `IncludeProject` names
2. Injects publishing properties directly into compilation state using MSBuild Construction API
3. Applies configuration anchors by mapping source files to target locations
4. Supports binary trimming when `trimBinaries="true"`

### MSBuild Integration
The engine uses MSBuild Construction API exclusively for all project modifications:
```csharp
var propertyGroup = project.Root.AddPropertyGroup();
propertyGroup.SetProperty("PublishSingleFile", "true");
propertyGroup.SetProperty("SelfContained", "true");
propertyGroup.SetProperty("PublishTrimmed", "true");
```

## Best Practices

1. **Use ConfigAnchors for Configuration Management**: Map configuration files to appropriate targets during different build environments
2. **Leverage IncludeProject for Multi-Project Builds**: Define which projects should be included in specific publishing profiles
3. **Enable TrimBinaries for Production**: Set `trimBinaries="true"` for production builds to reduce binary size
4. **Use ExcludeGlobs for File Filtering**: Specify files to exclude from the final package using semicolon-separated globs

## Backward Compatibility

The implementation maintains full backward compatibility with existing pbx configurations. All existing functionality continues to work without modification, while new publishing profile features are opt-in.

## Error Handling

The engine provides comprehensive error handling:
- Invalid XML structure detection
- Missing required attributes validation
- Project name resolution failures
- Configuration anchor mapping errors

This documentation provides a complete reference for implementing and using the Dynamic XML-Driven Publishing Model Engine in pbx, enabling flexible and powerful publishing workflows through file-driven configuration.
