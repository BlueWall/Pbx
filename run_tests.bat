@echo off
setlocal
cd /d "%~dp0"
rem Windows mirror of run_tests.sh: build and run the xUnit suite.

echo Building test project...
dotnet build Pbx.Core.Tests\Pbx.Core.Tests.csproj
if errorlevel 1 exit /b 1

echo Running tests...
dotnet test Pbx.Core.Tests\Pbx.Core.Tests.csproj --verbosity normal
set "RC=%ERRORLEVEL%"

echo Test execution completed.
exit /b %RC%
