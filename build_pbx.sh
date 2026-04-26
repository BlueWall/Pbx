#!/bin/bash
# Publish Pbx.Cli as a Single-File Binary for linux-x64
echo "Building Pbx.Cli for linux-x64..."

SERIAL=$(date +%Y%m%d%H%M%S)

echo "namespace Pbx.Cli {" > Pbx.Cli/VersionInfo.cs
echo "    public static class VersionInfo {" >> Pbx.Cli/VersionInfo.cs
echo "        public const string BuildSerial = \"$SERIAL\";" >> Pbx.Cli/VersionInfo.cs
echo "    }" >> Pbx.Cli/VersionInfo.cs
echo "}" >> Pbx.Cli/VersionInfo.cs

dotnet publish Pbx.Cli/Pbx.Cli.csproj \
    -c Release \
    -r linux-x64 \
    --self-contained false \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -o ./bin_out

if [ -f "./bin_out/Pbx.Cli" ]; then
    mv ./bin_out/Pbx.Cli ./pbx
    chmod +x ./pbx
    rm -rf ./bin_out
    echo "SUCCESS: binary created as './pbx'"
else
    echo "ERROR: Build failed."
    exit 1
fi
