@echo off
setlocal
cd /d "%~dp0"
rem Windows mirror of build_pbx.sh: publish Pbx.Cli as a single-file binary
rem for win-x64 and place it at the repository root as .\pbx.exe.

echo Building Pbx.Cli for win-x64...

dotnet publish Pbx.Cli\Pbx.Cli.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o bin_out
if errorlevel 1 goto :failed

if exist bin_out\pbx.exe (
    move /y bin_out\pbx.exe pbx.exe >nul || exit /b 1
    rmdir /s /q bin_out
    echo SUCCESS: binary created as '.\pbx.exe'
    exit /b 0
)

:failed
echo ERROR: Build failed.
exit /b 1
