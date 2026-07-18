---
name: pbx-test-sequencer
description: Evaluates pbx output errors, finds the bug in the pbx source code, applies a fix, cleans, and runs the generation loop until the output perfectly matches the prebuild specification.
---

# 🛑 CRITICAL GUARDRAIL — READ THIS FIRST
- **NEVER modify, create, or manually edit any file inside the `/team/Indigo/BlueWall.Ws/TestDir/OpenSim` directory tree.** - Do not use file-writing tools to fix `.csproj` or `prebuild.xml` files. 
- The ONLY way to change OpenSim files is by fixing the `pbx` source code, rebuilding `pbx`, and letting `pbx` generate/sync the files via the command line.
- Any direct modification of an OpenSim file is a failure of this mission.

---

## 🌐 Global Variables & Constants
Define these constants once. When executing any step below, substitute these variables dynamically:
*   **`AGENT_ENV`**: `/team/Indigo/BlueWall.Ws/etc/conf.d/workspace-env`


# PBX Source Code Repair Playbook

Execute these steps in a continuous loop until the generated `OpenSim.Tests.Common.csproj` naturally matches the `prebuild.xml` rules perfectly.

### Step 1: Clean & Generate
1. Navigate to the active test directory, load utilities into the path, and run the clean utility:
    ```bash
        source {{AGENT_ENV}} && \
        cd {{OPENSIM_DIR}} && \
        {{SUPERCLEAN}}
    ```
2. Run your utility to sync/generate project files:
    ```bash
        source {{AGENT_ENV}} && \
        cd {{OPENSIM_DIR}} && dotnet {{PBX_CMD}} --file ./prebuild.xml
    ```

### Step 2: Audit Output Mismatches
1. Navigate to the active test directory and examine the .csproj files for correctness
    ```bash
        find . -name "*.csproj" -exec sh -c '
          out=$(dotnet msbuild "{}" -getItem:None)
          if echo "$out" | grep -q "bin/"; then
            if ! echo "$out" | grep -q "\"Visible\": \"False\""; then
              echo "❌ Verification Failed: {} contains visible bin items!"
              exit 1
            fi
          fi
        ' \; && echo " Verification Complete!"
    ```

4. *If there are zero projects missing `<Visible>False</Visible>`, stop and report success.*

### Step 3: Locate and Fix the Bug in PBX Source
1. Look at the mismatch. Open and inspect the source code files of your **`pbx` project only**.
2. Locate the logic handling that specific XML translation (e.g., look for where `PackageReference` fields map back to `prebuild.xml` elements).
3. Apply the code fix **only** to the `pbx` source files.

### Step 4: Recompile PBX & Restart Loop
1. Rebuild your utility so the binary updates in your path:
   `dotnet build /path/to/pbx/project/pbx.csproj -c Release`
2. Loop back to **Step 1**.