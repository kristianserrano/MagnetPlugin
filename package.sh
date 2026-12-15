#!/usr/bin/env bash
# Build, pack, and verify a distributable .lplug4 archive for MagnetPlugin.
#
# Usage:
#   ./package.sh
#   ./package.sh --configuration Release
#   ./package.sh --output ./Magnet-0.1.0.lplug4
set -euo pipefail

WORKSPACE_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$WORKSPACE_ROOT"

CONFIGURATION="Release"
OUTPUT_PATH=""
PRINT_METADATA="false"

usage() {
  cat <<'EOF'
Usage: ./package.sh [--configuration Release|Debug] [--output <path.lplug4>] [--print-metadata]
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --configuration|-c)
      [[ $# -ge 2 ]] || { echo "ERROR: $1 requires a value." >&2; usage >&2; exit 1; }
      CONFIGURATION="$2"
      shift 2
      ;;
    --output|-o)
      [[ $# -ge 2 ]] || { echo "ERROR: $1 requires a value." >&2; usage >&2; exit 1; }
      OUTPUT_PATH="$2"
      shift 2
      ;;
    --print-metadata)
      PRINT_METADATA="true"
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "ERROR: Unknown argument: $1" >&2
      usage >&2
      exit 1
      ;;
  esac
done

if [[ "$CONFIGURATION" != "Release" && "$CONFIGURATION" != "Debug" ]]; then
  echo "ERROR: Configuration must be Release or Debug (got '$CONFIGURATION')." >&2
  exit 1
fi

METADATA_FILE="$WORKSPACE_ROOT/src/package/metadata/LoupedeckPackage.yaml"
if [[ ! -f "$METADATA_FILE" ]]; then
  echo "ERROR: Missing metadata file at $METADATA_FILE" >&2
  exit 1
fi

read_yaml_field() {
  local field="$1"
  awk -v key="$field" '
    $0 ~ "^" key ":[[:space:]]*" {
      sub("^" key ":[[:space:]]*", "")
      sub(/\r$/, "")
      gsub(/^["'\'']|["'\'']$/, "")
      print
      exit
    }
  ' "$METADATA_FILE"
}

PLUGIN_NAME="$(read_yaml_field name)"
VERSION="$(read_yaml_field version)"

if [[ -z "$PLUGIN_NAME" || -z "$VERSION" ]]; then
  echo "ERROR: Could not read 'name' or 'version' from $METADATA_FILE" >&2
  exit 1
fi

if [[ "$PRINT_METADATA" == "true" ]]; then
  printf 'name=%s\nversion=%s\n' "$PLUGIN_NAME" "$VERSION"
  exit 0
fi

for tool in dotnet logiplugintool python3; do
  if ! command -v "$tool" >/dev/null 2>&1; then
    echo "ERROR: Required tool '$tool' was not found in PATH." >&2
    exit 1
  fi
done

BUILD_OUTPUT_PATH="$WORKSPACE_ROOT/bin/$CONFIGURATION"
if [[ -z "$OUTPUT_PATH" ]]; then
  OUTPUT_PATH="$WORKSPACE_ROOT/$PLUGIN_NAME-$VERSION.lplug4"
fi

echo "==> Packaging $PLUGIN_NAME v$VERSION ($CONFIGURATION)"

# Clean configuration output so stale files from previous builds cannot enter the archive.
rm -rf "$BUILD_OUTPUT_PATH"
rm -f "$OUTPUT_PATH"

echo "==> Building src/MagnetPlugin.csproj ($CONFIGURATION, SkipPluginDeploy=true)"
dotnet build "$WORKSPACE_ROOT/src/MagnetPlugin.csproj" \
  -c "$CONFIGURATION" \
  -p:SkipPluginDeploy=true \
  --no-incremental \
  -warnaserror \
  -nologo

echo "==> Packing $BUILD_OUTPUT_PATH -> $OUTPUT_PATH"
logiplugintool pack "$BUILD_OUTPUT_PATH" "$OUTPUT_PATH"

if [[ ! -f "$OUTPUT_PATH" ]]; then
  echo "ERROR: Expected package was not created at $OUTPUT_PATH" >&2
  exit 1
fi

echo "==> Verifying package with logiplugintool"
if ! logiplugintool verify "$OUTPUT_PATH"; then
  rm -f "$OUTPUT_PATH"
  echo "ERROR: logiplugintool verify failed; removed $OUTPUT_PATH" >&2
  exit 1
fi

echo "==> Inspecting archive contents"
if ! PACKAGE_PATH="$OUTPUT_PATH" \
     EXPECTED_NAME="$PLUGIN_NAME" \
     EXPECTED_VERSION="$VERSION" \
     CONFIGURATION="$CONFIGURATION" \
     WORKSPACE_ROOT="$WORKSPACE_ROOT" \
     python3 - <<'PY'
import json
import os
import sys
import zipfile

package_path = os.environ["PACKAGE_PATH"]
expected_name = os.environ["EXPECTED_NAME"]
expected_version = os.environ["EXPECTED_VERSION"]
configuration = os.environ["CONFIGURATION"]
workspace_root = os.environ["WORKSPACE_ROOT"]
home = os.path.expanduser("~")

problems = []

with zipfile.ZipFile(package_path) as zf:
    names = zf.namelist()
    name_set = set(names)

    required_files = [
        "metadata/LoupedeckPackage.yaml",
        "metadata/Icon256x256.png",
        "mac/MagnetPlugin.dll",
        "mac/MagnetPlugin.deps.json",
        "licenses/LICENSE",
        "licenses/THIRD_PARTY_NOTICES.md",
    ]
    for req in required_files:
        if req not in name_set:
            problems.append(f"missing required file: {req}")

    if "metadata/LoupedeckPackage.yaml" in name_set:
        manifest_text = zf.read("metadata/LoupedeckPackage.yaml").decode("utf-8", "replace")
        fields = {}
        for line in manifest_text.splitlines():
            if ":" in line and not line.lstrip().startswith("#"):
                k, v = line.split(":", 1)
                if k == k.strip():
                    fields[k] = v.strip().strip("\"'")
        if fields.get("name") != expected_name:
            problems.append(f"manifest name mismatch: expected '{expected_name}', got '{fields.get('name')}'")
        if fields.get("version") != expected_version:
            problems.append(f"manifest version mismatch: expected '{expected_version}', got '{fields.get('version')}'")
        mac_folder = fields.get("pluginFolderMac", "").strip("/")
        plugin_file = fields.get("pluginFileName", "")
        if mac_folder and plugin_file:
            expected_dll = f"{mac_folder}/{plugin_file}"
            if expected_dll not in name_set:
                problems.append(f"manifest entry binary missing: {expected_dll}")

    if "mac/MagnetPlugin.deps.json" in name_set:
        deps = json.loads(zf.read("mac/MagnetPlugin.deps.json").decode("utf-8"))
        runtime_target = deps.get("runtimeTarget", {}).get("name", "")
        if "osx-" in runtime_target or "win-" in runtime_target:
            problems.append(f"mac/MagnetPlugin.deps.json has architecture-pinned runtimeTarget: {runtime_target}")

    for n in names:
        lower = n.lower()
        base = os.path.basename(n)
        if base == ".DS_Store":
            problems.append(f"unwanted macOS metadata file: {n}")
        if base.lower() == "pluginapi.dll":
            problems.append(f"bundled host SDK assembly must not ship: {n}")
        if configuration == "Release" and lower.endswith(".pdb"):
            problems.append(f"debug symbols must not ship in Release: {n}")

    if configuration == "Release":
        needles = []
        for raw in (home, workspace_root):
            if raw:
                needles.append(raw.encode("utf-8"))
                needles.append(raw.encode("utf-16-le"))
        for n in names:
            data = zf.read(n)
            if any(needle in data for needle in needles):
                problems.append(f"build machine path leaked in: {n}")

if problems:
    for p in problems:
        print(f"  - {p}", file=sys.stderr)
    sys.exit(1)

print(f"Verified {len(names)} archive entries (name={expected_name}, version={expected_version}).")
PY
then
  rm -f "$OUTPUT_PATH"
  echo "ERROR: Package content verification failed; removed $OUTPUT_PATH" >&2
  exit 1
fi

echo "==> Package metadata"
METADATA_RAW="$(logiplugintool metadata "$OUTPUT_PATH")"
printf '%s\n' "$METADATA_RAW" | python3 -c '
import re, sys
text = sys.stdin.read()
print(re.sub(r"(\"icon[0-9]+x[0-9]+\":\s*\")([^\"]{64,})(\")", lambda m: f"{m.group(1)}<base64 PNG, {len(m.group(2))} chars>{m.group(3)}", text), end="")
'

FILE_SIZE="$(du -h "$OUTPUT_PATH" | awk '{print $1}')"
echo ""
echo "DONE"
echo "Package: $OUTPUT_PATH ($FILE_SIZE)"
