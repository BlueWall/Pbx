#!/usr/bin/env bash
# Pbx release builder — TASK-027.
#
# Modes:
#   ./release.sh core               Pbx.Core library package (dist/core/Pbx.Core.<version>.nupkg),
#                                  self-tested by restoring a consumer project pinned to the
#                                  major range [major.0.0, next-major.0.0) from the local feed.
#   ./release.sh tool              .NET global tool package (dist/tool/Pbx.<version>.nupkg),
#                                  self-tested by installing it into an isolated tool path.
#   ./release.sh bins              framework-dependent set for the host RID into Pbx/bin/
#                                  (the in-tree "legacy Prebuild.dll" model).
#   ./release.sh archives          self-contained single-file binaries for the full RID
#                                  matrix (dist/pbx-<version>-<rid>.tar.gz|zip) + SHA256SUMS.
#   ./release.sh place <root>      copy the framework-dependent set into <root>/bin/
#                                  (e.g. an OpenSim checkout, replicating the legacy
#                                  dotnet bin/prebuild.dll placement).
#   ./release.sh all               core + tool + archives + SHA256SUMS (default).
#
# The tool/binary version is read from Pbx.Cli/Pbx.Cli.csproj (<Version>) — the
# single source of truth shared by the banner, /version, the nupkg, and the
# archives. The Pbx.Core package version is read from Pbx.Core/Pbx.Core.csproj
# (<Version>) — the Core API contract (major bump = breaking; see CoreVersion).
set -euo pipefail
cd "$(dirname "$0")"

CLI=Pbx.Cli/Pbx.Cli.csproj
CORE=Pbx.Core/Pbx.Core.csproj
DIST=dist
RIDS=(linux-x64 linux-arm64 osx-x64 osx-arm64 win-x64)

read_version() { # read_version <csproj>
    sed -n 's:.*<Version>\([^<]*\)</Version>.*:\1:p' "$1" | head -1
}

VERSION=$(read_version "$CLI")
CORE_VERSION=$(read_version "$CORE")
if [ -z "$VERSION" ] || [ -z "$CORE_VERSION" ]; then
    echo "ERROR: could not read <Version> from $CLI or $CORE" >&2
    exit 1
fi

HOST_RID=$(python3 -c "import platform; print(f'{platform.system().lower()}-{platform.machine().lower()}')" 2>/dev/null || echo "")
case "$HOST_RID" in
    linux-x86_64)   HOST_RID=linux-x64 ;;
    linux-aarch64)  HOST_RID=linux-arm64 ;;
    darwin-x86_64)  HOST_RID=osx-x64 ;;
    darwin-arm64)   HOST_RID=osx-arm64 ;;
    windows-x86_64|windows-amd64) HOST_RID=win-x64 ;;
    windows-arm64)   HOST_RID=win-arm64 ;;
esac

publish() { # publish <rid> <selfcontained> <outdir>
    dotnet publish "$CLI" -c Release -r "$1" --self-contained "$2" \
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
        -o "$3" --nologo -v q
}

build_core() {
    echo "==> Packing Pbx.Core library (Pbx.Core $CORE_VERSION)..."
    mkdir -p "$DIST/core"
    dotnet pack "$CORE" -c Release -o "$DIST/core" --nologo -v q

    # Empirical gates on the documented consumption contract: a consumer pinned
    # to the current major range [major.0.0, next-major.0.0) MUST restore;
    # a consumer pinned to a future major MUST NOT (that is the whole point of
    # the major-bump-is-breaking contract — prove the range actually binds).
    local consumer="$DIST/core-consumer"
    local major="${CORE_VERSION%%.*}"
    rm -rf "$consumer"; mkdir -p "$consumer"
    cat > "$consumer/consumer.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Pbx.Core" Version="[$major.0.0,$((major + 1)).0.0)" />
  </ItemGroup>
</Project>
EOF
    export RestoreAdditionalProjectSources="$PWD/$DIST/core"
    if ! dotnet restore "$consumer/consumer.csproj" --nologo -v q; then
        echo "ERROR: consumer pinned to [$major.0.0,$((major + 1)).0.0) failed to restore" >&2
        exit 1
    fi
    cat > "$consumer/consumer.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Pbx.Core" Version="[$((major + 1)).0.0,$((major + 2)).0.0)" />
  </ItemGroup>
</Project>
EOF
    if dotnet restore "$consumer/consumer.csproj" --nologo -v q >/dev/null 2>&1; then
        echo "ERROR: consumer pinned to future major [$((major + 1)).0.0,...) unexpectedly restored" >&2
        exit 1
    fi
    rm -rf "$consumer"
    echo "OK: Pbx.Core $CORE_VERSION packed; major-range pinning self-tested -> $DIST/core/"
}

build_tool() {
    echo "==> Packing .NET global tool (Pbx $VERSION)..."
    mkdir -p "$DIST/tool"
    dotnet pack "$CLI" -c Release -o "$DIST/tool" --nologo -v q

    # Empirical gate: install into an isolated tool path and run it. A tool
    # package that cannot be installed/self-tested is not a release artifact.
    local toolroot="$DIST/toolroot"
    rm -rf "$toolroot"
    DOTNET_CLI_TELEMETRY_OPTOUT=1 dotnet tool install --tool-path "$toolroot" \
        --add-source "$DIST/tool" Pbx
    "$toolroot/pbx" /version
    echo "OK: global tool self-tested -> $toolroot/pbx"
}

build_bins() {
    echo "==> Framework-dependent managed set for $HOST_RID -> Pbx/bin/ ..."
    local out="Pbx/bin.release.tmp"
    rm -rf "$out"
    # Multi-file framework-dependent publish (NO single-file): the managed set
    # {pbx.dll + pbx apphost shim + deps/runtimeconfig + dependencies} is the
    # Pbx equivalent of the legacy dotnet bin/prebuild.dll placement model.
    dotnet publish "$CLI" -c Release -r "$HOST_RID" --self-contained false \
        -p:PublishSingleFile=false -o "$out" --nologo -v q
    mkdir -p Pbx/bin
    cp "$out/pbx" "$out/pbx.dll" "$out/pbx.deps.json" "$out/pbx.runtimeconfig.json" \
       "$out/Pbx.Core.dll" "$out/Microsoft.Build.Locator.dll" Pbx/bin/
    rm -rf "$out"
    echo "OK: framework-dependent set in Pbx/bin/"
}

place() { # place <opensim-root>
    local root="${1:?usage: ./release.sh place <opensim-root> (an OpenSim checkout)}"
    [ -d "$root" ] || { echo "ERROR: not a directory: $root" >&2; exit 1; }
    [ -f Pbx/bin/pbx.dll ] || build_bins
    mkdir -p "$root/bin"
    cp Pbx/bin/pbx Pbx/bin/pbx.dll Pbx/bin/pbx.deps.json Pbx/bin/pbx.runtimeconfig.json \
       Pbx/bin/Pbx.Core.dll Pbx/bin/Microsoft.Build.Locator.dll "$root/bin/"
    echo "OK: placed framework-dependent Pbx set in $root/bin/"
    echo "    invoke: dotnet bin/pbx.dll /file prebuild.xml   (or ./bin/pbx /file prebuild.xml)"
}

build_archives() {
    echo "==> Building self-contained single-file archives for: ${RIDS[*]}"
    mkdir -p "$DIST/stage"
    rm -f "$DIST"/pbx-"$VERSION"-*.tar.gz "$DIST"/pbx-"$VERSION"-*.zip
    local rid stage exe
    for rid in "${RIDS[@]}"; do
        local out="$DIST/single/$rid"
        rm -rf "$out"
        echo "    -> $rid"
        publish "$rid" true "$out"
        exe=pbx; [ "$rid" = "win-x64" ] && exe=pbx.exe
        [ -f "$out/$exe" ] || { echo "ERROR: publish produced no $exe for $rid" >&2; exit 1; }
        stage="$DIST/stage/pbx-$VERSION-$rid"
        rm -rf "$stage"; mkdir -p "$stage"
        cp "$out/$exe" "$stage/"
        cp -r contrib/completion "$stage/completion"
        local listing
        if [[ "$rid" == win-* ]]; then
            (cd "$DIST/stage" && zip -q -r "../pbx-$VERSION-$rid.zip" "pbx-$VERSION-$rid")
            listing=$(unzip -l "dist/pbx-$VERSION-$rid.zip")
            grep -q "pbx.exe" <<<"$listing" || { echo "ERROR: win archive is missing pbx.exe" >&2; exit 1; }
        else
            tar -czf "dist/pbx-$VERSION-$rid.tar.gz" -C "$DIST/stage" "pbx-$VERSION-$rid"
            listing=$(tar -tzf "dist/pbx-$VERSION-$rid.tar.gz")
            grep -q "/pbx$" <<<"$listing" || { echo "ERROR: $rid archive is missing pbx" >&2; exit 1; }
        fi
    done
    rm -rf "$DIST/stage" "$DIST/single"
    (cd "$DIST" && sha256sum pbx-"$VERSION"-*.tar.gz pbx-"$VERSION"-*.zip > SHA256SUMS)
    echo "OK: archives + SHA256SUMS in $DIST/"
}

mode="${1:-all}"
case "$mode" in
    core)     build_core ;;
    tool)     build_tool ;;
    bins)     build_bins ;;
    place)    shift; place "${1:-}" ;;
    archives) build_archives ;;
    all)      build_core; build_tool; build_archives ;;
    *)        echo "usage: ./release.sh [core|tool|bins|archives|place <root>|all]" >&2; exit 2 ;;
esac
echo "Pbx $VERSION distribution artifacts: $DIST/"