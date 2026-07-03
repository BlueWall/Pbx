using System;
using System.IO;
using System.Linq;
using Pbx.Core.Model;
using Xunit;

namespace Pbx.Core.Tests
{
    public class ParserTests
    {
        [Fact]
        public void Parse_WithValidPrebuildFile_ShouldReturnPrebuildDefinition()
        {
            // Arrange
            var parser = new Parser();
            
            // Create a simple test prebuild file
            var testFilePath = Path.GetFullPath("test-prebuild.xml");
            
            var testContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.0"">
  <Solution name=""TestSolution"">
    <Project name=""TestProject"" path=""TestProject.csproj"">
      <Reference name=""System"" path=""System.dll"" localCopy=""false"" />
      <PackageReference Include=""Newtonsoft.Json"" Version=""13.0.1"" />
      <Files>
        <Match path=""*.cs"" pattern=""*"" recurse=""false"" buildAction=""Compile"" />
      </Files>
    </Project>
  </Solution>
</Prebuild>";

            File.WriteAllText(testFilePath, testContent);

            try
            {
                // Act
                var result = parser.Parse(testFilePath);

                // Assert
                Assert.NotNull(result);
                Assert.NotEmpty(result.Solutions);
                Assert.Equal(1, result.Solutions.Count);
                Assert.Equal("TestSolution", result.Solutions[0].Name);
                Assert.NotEmpty(result.Solutions[0].Projects);
                Assert.Equal(1, result.Solutions[0].Projects.Count);
                Assert.Equal("TestProject", result.Solutions[0].Projects[0].Name);
            }
            finally
            {
                // Cleanup
                if (File.Exists(testFilePath))
                    File.Delete(testFilePath);
            }
        }

        [Fact]
        public void Parse_WithNonExistentFile_ShouldThrowFileNotFoundException()
        {
            // Arrange
            var parser = new Parser();
            var nonExistentPath = Path.GetFullPath("non-existent-file.xml");

            // Act & Assert
            Assert.Throws<FileNotFoundException>(() => parser.Parse(nonExistentPath));
        }

        [Fact]
        public void Parse_WithIncludeElement_ShouldProcessIncludedFile()
        {
            // Arrange
            var parser = new Parser();
            
            // Create main prebuild file
            var mainFilePath = Path.GetFullPath("main-prebuild.xml");
            var includeFilePath = Path.GetFullPath("included-prebuild.xml");
            
            var mainContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.0"">
  <Include file=""included-prebuild.xml"" />
</Prebuild>";

            var includeContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.0"">
  <Solution name=""IncludedSolution"">
    <Project name=""IncludedProject"" path=""IncludedProject.csproj"" />
  </Solution>
</Prebuild>";

            File.WriteAllText(mainFilePath, mainContent);
            File.WriteAllText(includeFilePath, includeContent);

            try
            {
                // Act
                var result = parser.Parse(mainFilePath);

                // Assert
                Assert.NotNull(result);
                Assert.NotEmpty(result.Solutions);
                Assert.Equal(1, result.Solutions.Count);
                Assert.Equal("IncludedSolution", result.Solutions[0].Name);
                Assert.NotEmpty(result.Solutions[0].Projects);
                Assert.Equal(1, result.Solutions[0].Projects.Count);
                Assert.Equal("IncludedProject", result.Solutions[0].Projects[0].Name);
            }
            finally
            {
                // Cleanup
                if (File.Exists(mainFilePath))
                    File.Delete(mainFilePath);
                if (File.Exists(includeFilePath))
                    File.Delete(includeFilePath);
            }
        }

        [Fact]
        public void Parse_WithCircularInclude_ShouldHandleGracefully()
        {
            // Arrange
            var parser = new Parser();
            
            // Create circular reference files
            var file1Path = Path.GetFullPath("file1.xml");
            var file2Path = Path.GetFullPath("file2.xml");
            
            var content1 = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.0"">
  <Include file=""file2.xml"" />
</Prebuild>";

            var content2 = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.0"">
  <Include file=""file1.xml"" />
</Prebuild>";

            File.WriteAllText(file1Path, content1);
            File.WriteAllText(file2Path, content2);

            try
            {
                // Act
                var result = parser.Parse(file1Path);

                // Assert - Should not throw exception and should handle circular reference gracefully
                Assert.NotNull(result);
            }
            finally
            {
                // Cleanup
                if (File.Exists(file1Path))
                    File.Delete(file1Path);
                if (File.Exists(file2Path))
                    File.Delete(file2Path);
            }
        }

        [Fact]
        public void Parse_WithDefaultTestFixtures_ShouldParseCorrectly()
        {
            // Arrange
            var parser = new Parser();
            var testFilePath = Path.GetFullPath("fixtures-prebuild.xml");
            
            var testContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.0"">
  <DefaultTestFixtures>
    <PackageReference Include=""xunit"" Version=""2.4.2"" />
    <PackageReference Include=""Moq"" Version=""4.18.4"" />
  </DefaultTestFixtures>
  <Solution name=""TestSolution"">
    <Project name=""TestProject"" path=""TestProject.csproj"" />
  </Solution>
</Prebuild>";

            File.WriteAllText(testFilePath, testContent);

            try
            {
                // Act
                var result = parser.Parse(testFilePath);

                // Assert
                Assert.NotNull(result);
                Assert.NotEmpty(result.DefaultTestFixtures);
                Assert.Equal(2, result.DefaultTestFixtures.Count);
                Assert.Equal("xunit", result.DefaultTestFixtures[0].Name);
                Assert.Equal("Moq", result.DefaultTestFixtures[1].Name);
            }
            finally
            {
                // Cleanup
                if (File.Exists(testFilePath))
                    File.Delete(testFilePath);
            }
        }

        [Fact]
        public void Parse_WithProjectReferences_ShouldParseCorrectly()
        {
            // Arrange
            var parser = new Parser();
            var testFilePath = Path.GetFullPath("references-prebuild.xml");
            
            var testContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.0"">
  <Solution name=""TestSolution"">
    <Project name=""TestProject"" path=""TestProject.csproj"">
      <Reference name=""System"" path=""System.dll"" localCopy=""false"" />
      <Reference name=""Newtonsoft.Json"" path=""Newtonsoft.Json.dll"" localCopy=""true"" />
    </Project>
  </Solution>
</Prebuild>";

            File.WriteAllText(testFilePath, testContent);

            try
            {
                // Act
                var result = parser.Parse(testFilePath);

                // Assert
                Assert.NotNull(result);
                Assert.NotEmpty(result.Solutions);
                Assert.Equal(1, result.Solutions.Count);
                Assert.NotEmpty(result.Solutions[0].Projects);
                Assert.Equal(1, result.Solutions[0].Projects.Count);
                Assert.NotEmpty(result.Solutions[0].Projects[0].References);
                Assert.Equal(2, result.Solutions[0].Projects[0].References.Count);
            }
            finally
            {
                // Cleanup
                if (File.Exists(testFilePath))
                    File.Delete(testFilePath);
            }
        }

        [Fact]
        public void Parse_WithPackageReferences_ShouldParseCorrectly()
        {
            // Arrange
            var parser = new Parser();
            var testFilePath = Path.GetFullPath("packages-prebuild.xml");
            
            var testContent = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Prebuild version=""1.0"">
  <Solution name=""TestSolution"">
    <Project name=""TestProject"" path=""TestProject.csproj"">
      <PackageReference Include=""Newtonsoft.Json"" Version=""13.0.1"" />
      <PackageReference Include=""xunit"" Version=""2.4.2"" />
    </Project>
  </Solution>
</Prebuild>";

            File.WriteAllText(testFilePath, testContent);

            try
            {
                // Act
                var result = parser.Parse(testFilePath);

                // Assert
                Assert.NotNull(result);
                Assert.NotEmpty(result.Solutions);
                Assert.Equal(1, result.Solutions.Count);
                Assert.NotEmpty(result.Solutions[0].Projects);
                Assert.Equal(1, result.Solutions[0].Projects.Count);
                Assert.NotEmpty(result.Solutions[0].Projects[0].PackageReferences);
                Assert.Equal(2, result.Solutions[0].Projects[0].PackageReferences.Count);
            }
            finally
            {
                // Cleanup
                if (File.Exists(testFilePath))
                    File.Delete(testFilePath);
            }
        }
    }
}