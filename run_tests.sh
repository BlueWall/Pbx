#!/bin/bash

echo "Building test project..."
dotnet build Pbx.Core.Tests/Pbx.Core.Tests.csproj

echo "Running tests..."
dotnet test Pbx.Core.Tests/Pbx.Core.Tests.csproj --verbosity normal

echo "Test execution completed."