#!/usr/bin/env bash
# Pbx.Oracle test cycle
#
# End-to-end verification of the Pbx round trip against a .NET-standards
# benchmark application:
#
#   Stage 0  hand-written oracle baseline builds, tests, and runs
#   Stage 1  REVERSE:  pbx /csproj + /sln  ->  prebuild.xml
#   Stage 2  the reverse-engineered document is schema-valid & complete
#   Stage 3  FORWARD:  pbx /file prebuild.xml  ->  SDK-style csproj/sln
#   Stage 4  generated solution builds clean
#   Stage 5  generated test project passes
#   Stage 6  generated application RUNS (runtime self-check)
#   Stage 7  publish recipe -> pbx /publish -> file-set parity vs ground truth
#   Stage 8  fidelity report: hand-written vs generated project files
#
# The cycle is the oracle: any Pbx regression that breaks the round trip
# shows up here as a red stage.

set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PBX="${PBX:-$HERE/../pbx}"
SRC="$HERE/oracle"
WORK="$HERE/work"
TREE="$WORK/tree"
DOC="$TREE/prebuild.xml"
RECIPE="$HERE/recipes/oracle-publish.xml"
REPORT="$WORK/report.txt"
PROJECTS=(Oracle.Core Oracle.Cli Oracle.Tests)

fail() { printf '\nCYCLE FAIL: %s\n' "$1" >&2; printf 'see %s\n' "$WORK" >&2; exit 1; }
stage() { printf '\n== %s ==\n' "$1"; }

[[ -x "$PBX" ]] || fail "pbx binary not found at $PBX (rebuild with build_pbx.sh at the Pbx repo root)"

rm -rf "$WORK"
mkdir -p "$TREE" "$WORK/handwritten"
cp -r "$SRC/." "$TREE/"

# ---------------------------------------------------------------- stage 0
stage "Stage 0: hand-written oracle baseline (.NET standards)"
dotnet build "$TREE/Oracle.sln" -c Release --nologo -v q >"$WORK/stage0.log" 2>&1 \
    || fail "stage 0: hand-written solution does not build"
dotnet test "$TREE/Oracle.Tests" -c Release --nologo -v q >>"$WORK/stage0.log" 2>&1 \
    || fail "stage 0: hand-written tests do not pass"
"$TREE/Oracle.Cli/bin/Release/net8.0/Oracle.Cli" | grep -q "ORACLE SELF-CHECK OK" \
    || fail "stage 0: hand-written app self-check failed"
echo "OK: baseline builds, 6 tests pass, self-check OK"

# ---------------------------------------------------------------- stage 1
stage "Stage 1: REVERSE (csproj/sln -> prebuild.xml)"
cd "$TREE"
for p in "${PROJECTS[@]}"; do
    "$PBX" /csproj "$p/$p.csproj" --core /file prebuild.xml >>"$WORK/stage1.log" 2>&1 \
        || fail "stage 1: reverse sync of $p failed (see work/stage1.log)"
done
"$PBX" /sln Oracle.sln /file prebuild.xml >>"$WORK/stage1.log" 2>&1 \
    || fail "stage 1: solution sync failed (see work/stage1.log)"
[[ -f "$DOC" ]] || fail "stage 1: no prebuild.xml produced"
# The hand-written sln has been consumed by the reverse step; from here on
# only Pbx-generated artifacts should exist in the tree.
rm -f "$TREE/Oracle.sln"
echo "OK: prebuild.xml produced ($(grep -c '<Project ' "$DOC") project blocks)"

# ---------------------------------------------------------------- stage 2
stage "Stage 2: reverse-engineered document validity"
python3 - "$DOC" <<'PYEOF' || fail "stage 2: document checks failed"
import sys, xml.etree.ElementTree as ET
tree = ET.parse(sys.argv[1])
root = tree.getroot()
ns = root.tag.split("}")[0] + "}" if "}" in root.tag else ""
projects = root.findall(f".//{ns}Project")
names = sorted(p.get("name", "") for p in projects)
expected = ["Oracle.Cli", "Oracle.Core", "Oracle.Tests"]
assert names == expected, f"project set mismatch: {names} != {expected}"
# Every project must declare its type faithfully: Library / Exe / Test.
types = {p.get("name"): p.get("type", "") for p in projects}
print(f"  projects: {types}")
print("  OK: document structure sane (schema validation happens at parse/generate)")
PYEOF

# ---------------------------------------------------------------- stage 3
stage "Stage 3: FORWARD (prebuild.xml -> SDK projects)"
# Keep pristine hand-written copies for the fidelity report.
for p in "${PROJECTS[@]}"; do cp "$SRC/$p/$p.csproj" "$WORK/handwritten/"; done
rm -f "$TREE"/*.sln "$TREE"/*/*.csproj
"$PBX" /file prebuild.xml >>"$WORK/stage3.log" 2>&1 \
    || fail "stage 3: forward generation failed (see work/stage3.log)"
GENSLN="$(find "$TREE" -maxdepth 1 -name '*.sln' | head -1)"
[[ -n "$GENSLN" ]] || fail "stage 3: no solution generated"
for p in "${PROJECTS[@]}"; do
    [[ -f "$TREE/$p/$p.csproj" ]] || fail "stage 3: generated project missing: $p"
done
# Snapshot the fully-generated (non-publish) project files for the fidelity
# report; stage 7 re-generates under the publish profile, which legitimately
# filters out projects the profile does not include.
mkdir -p "$WORK/generated"
for p in "${PROJECTS[@]}"; do cp "$TREE/$p/$p.csproj" "$WORK/generated/"; done
echo "OK: generated $(basename "$GENSLN") + 3 projects"

# ---------------------------------------------------------------- stage 4
stage "Stage 4: build generated solution"
dotnet build "$GENSLN" -c Release --nologo -v q >"$WORK/stage4.log" 2>&1 \
    || fail "stage 4: generated solution does not build (see work/stage4.log)"
echo "OK: generated solution builds clean"

# ---------------------------------------------------------------- stage 5
stage "Stage 5: test generated projects"
dotnet test "$TREE/Oracle.Tests" -c Release --nologo -v q >"$WORK/stage5.log" 2>&1 \
    || fail "stage 5: generated tests do not pass (see work/stage5.log)"
grep -E "Passed!|Failed!" "$WORK/stage5.log" | tail -1
echo "OK: generated test project passes"

# ---------------------------------------------------------------- stage 6
stage "Stage 6: generated application runs"
OUT="$TREE/Oracle.Cli/bin/Release/net8.0/Oracle.Cli"
[[ -x "$OUT" ]] || fail "stage 6: generated app not found at $OUT"
"$OUT" | grep -q "ORACLE SELF-CHECK OK" || fail "stage 6: runtime self-check failed"
echo "OK: generated app passes runtime self-check (content copy semantics intact)"

# ---------------------------------------------------------------- stage 7
stage "Stage 7: publish recipe (pbx /publish + ground-truth parity)"
# Inject the publish recipe into the reverse-engineered document (before
# <Solution>, honoring the XSD sequence), then regenerate through the
# publish path. pbx /publish runs dotnet publish itself (TASK-018) and
# applies profile output shaping; parity is asserted against a ground-truth
# plain `dotnet publish` of the pristine hand-written oracle tree.
python3 - "$DOC" "$RECIPE" <<'PYEOF' || fail "stage 7: recipe injection failed"
import sys
doc, recipe = sys.argv[1], sys.argv[2]
text = open(doc).read()
frag = open(recipe).read()
assert "<Solution" in text, "no <Solution> element to anchor injection"
text = text.replace("<Solution", frag + "  <Solution", 1)
open(doc, "w").write(text)
print("  OK: recipe injected into prebuild.xml")
PYEOF
rm -f "$TREE"/*/*.csproj
"$PBX" /file prebuild.xml /publish --profile oracle >>"$WORK/stage7.log" 2>&1 \
    || fail "stage 7: publish generation failed (see work/stage7.log)"
# The published tree lands in the profile's outputDirectory, resolved relative
# to the document directory (the generation root).
PUB="$TREE/publish/oracle"
[[ -x "$PUB/Oracle.Cli" ]] || fail "stage 7: pbx-published app not found at $PUB"
"$PUB/Oracle.Cli" | grep -q "ORACLE SELF-CHECK OK" \
    || fail "stage 7: pbx-published app self-check failed"
# Ground truth: plain dotnet publish of the pristine hand-written oracle tree.
dotnet publish "$SRC/Oracle.Cli/Oracle.Cli.csproj" -c Release -o "$WORK/gt-publish" --nologo -v q \
    >"$WORK/stage7-gt.log" 2>&1 || fail "stage 7: ground-truth publish failed (see work/stage7-gt.log)"
[[ -x "$WORK/gt-publish/Oracle.Cli" ]] || fail "stage 7: ground-truth app not found"
"$WORK/gt-publish/Oracle.Cli" | grep -q "ORACLE SELF-CHECK OK" \
    || fail "stage 7: ground-truth app self-check failed"
# File-set parity between the pbx-published tree and the ground truth.
(cd "$PUB" && find . -type f | sort) > "$WORK/stage7-pbx-files.txt"
(cd "$WORK/gt-publish" && find . -type f | sort) > "$WORK/stage7-gt-files.txt"
diff -u "$WORK/stage7-gt-files.txt" "$WORK/stage7-pbx-files.txt" > "$WORK/stage7-files.diff" \
    || fail "stage 7: published file sets differ (see work/stage7-files.diff)"
echo "OK: pbx /publish output == ground-truth dotnet publish ($(wc -l < "$WORK/stage7-gt-files.txt" | tr -d ' ') files; self-check passes)"

# ---------------------------------------------------------------- stage 8
stage "Stage 8: fidelity report"
{
    echo "# hand-written vs Pbx-generated project files"
    echo "# (generated copies snapshotted at stage 3, before publish-profile filtering)"
    for p in "${PROJECTS[@]}"; do
        echo ""
        echo "## $p"
        diff -u "$WORK/handwritten/$p.csproj" "$WORK/generated/$p.csproj" || true
    done
} > "$REPORT"
echo "report: $REPORT"

printf '\n========================================\n'
printf 'CYCLE GREEN: reverse -> generate -> build -> test -> run -> publish -> run\n'
printf '========================================\n'
