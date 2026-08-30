# Pbx.Core Tests

This directory contains unit tests for the Pbx.Core library.

## Test Structure

The test suite covers the following key areas of the Parser class:

1. **Basic parsing functionality** - Parsing valid prebuild XML files
2. **Include processing** - Handling `<Include>` elements and processing instructions
3. **Error handling** - Non-existent files, circular references, schema validation
4. **Project structure parsing** - Projects with references, package references, and files
5. **Default test fixtures** - Parsing default test package references

## Running Tests

To run the tests:

```bash
# Build the test project
dotnet build Pbx.Core.Tests/Pbx.Core.Tests.csproj

# Run the tests
dotnet test Pbx.Core.Tests/Pbx.Core.Tests.csproj --verbosity normal
```

## Test Coverage

The tests verify:
- Parser correctly handles valid prebuild XML structures
- Include elements are processed properly
- Circular include references are handled gracefully
- Default test fixtures are parsed correctly
- Project references and package references are parsed correctly
- Error conditions are properly thrown for invalid inputs

## Files Created

- `Pbx.Core.Tests.csproj` - Test project file
- `ParserTests.cs` - Main test class with comprehensive test cases

The tests use xUnit framework and follow standard testing practices with proper cleanup of temporary files.