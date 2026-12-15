#!/usr/bin/env bash
# Run quality checks, build/package the .lplug4 archive, tag git, and publish a GitHub release.
#
# Usage:
#   ./release-local-gh.sh
#   ./release-local-gh.sh --draft
#   ./release-local-gh.sh --dry-run
#   ./release-local-gh.sh --tag v0.1.0 --repo owner/repo
set -euo pipefail

WORKSPACE_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$WORKSPACE_ROOT"

TAG=""
REPO=""
CONFIGURATION="Release"
DRAFT="false"
DRY_RUN="false"

usage() {
  cat <<'EOF'
Usage: ./release-local-gh.sh [--tag <vX.Y.Z>] [--repo <owner/repo>] [--configuration Release|Debug] [--draft] [--dry-run]
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --tag)
      [[ $# -ge 2 ]] || { echo "ERROR: $1 requires a value." >&2; usage >&2; exit 1; }
      TAG="$2"
      shift 2
      ;;
    --repo)
      [[ $# -ge 2 ]] || { echo "ERROR: $1 requires a value." >&2; usage >&2; exit 1; }
      REPO="$2"
      shift 2
      ;;
    --configuration|-c)
      [[ $# -ge 2 ]] || { echo "ERROR: $1 requires a value." >&2; usage >&2; exit 1; }
      CONFIGURATION="$2"
      shift 2
      ;;
    --draft)
      DRAFT="true"
      shift
      ;;
    --dry-run)
      DRY_RUN="true"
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

if [[ ! -f "$WORKSPACE_ROOT/CHANGELOG.md" ]]; then
  echo "ERROR: Missing CHANGELOG.md at $WORKSPACE_ROOT/CHANGELOG.md" >&2
  exit 1
fi

PLUGIN_NAME=""
VERSION=""
while IFS='=' read -r key value; do
  case "$key" in
    name) PLUGIN_NAME="$value" ;;
    version) VERSION="$value" ;;
  esac
done < <("$WORKSPACE_ROOT/package.sh" --print-metadata)

if [[ -z "$PLUGIN_NAME" || -z "$VERSION" ]]; then
  echo "ERROR: Could not read plugin name/version via ./package.sh --print-metadata" >&2
  exit 1
fi

if [[ -z "$TAG" ]]; then
  TAG="v$VERSION"
fi

TAG_VERSION="${TAG#v}"
if [[ "$TAG_VERSION" != "$VERSION" ]]; then
  echo "ERROR: Tag version ($TAG_VERSION) does not match LoupedeckPackage.yaml version ($VERSION)." >&2
  exit 1
fi

PACKAGE_FILE="$WORKSPACE_ROOT/$PLUGIN_NAME-$VERSION.lplug4"
TITLE="$PLUGIN_NAME $TAG"
NOTES_FILE="$(mktemp "${TMPDIR:-/tmp}/magnet-release-notes-XXXXXX.md")"
trap 'rm -f "$NOTES_FILE"' EXIT

echo "==> Extracting release notes for $VERSION from CHANGELOG.md"
awk -v ver="$VERSION" '
  index($0, "## [" ver "]") == 1 { in_section=1; next }
  in_section && index($0, "## [") == 1 { exit }
  in_section { print }
' "$WORKSPACE_ROOT/CHANGELOG.md" > "$NOTES_FILE"

if ! grep -q '[^[:space:]]' "$NOTES_FILE"; then
  echo "ERROR: No CHANGELOG.md section found for version $VERSION (expected '## [$VERSION]')." >&2
  exit 1
fi

echo "==> Running quality gate (./check.sh)"
"$WORKSPACE_ROOT/check.sh"

echo "==> Packaging plugin (./package.sh)"
"$WORKSPACE_ROOT/package.sh" --configuration "$CONFIGURATION" --output "$PACKAGE_FILE"

if [[ "$DRY_RUN" == "true" ]]; then
  echo ""
  echo "DRY RUN COMPLETE (no git tag pushed, no GitHub release created)"
  echo "Version: $VERSION"
  echo "Tag:     $TAG"
  echo "Package: $PACKAGE_FILE"
  echo "--- Release notes ---"
  cat "$NOTES_FILE"
  exit 0
fi

if ! command -v gh >/dev/null 2>&1; then
  echo "ERROR: GitHub CLI (gh) is required. Install with: brew install gh" >&2
  exit 1
fi

if ! gh auth status >/dev/null 2>&1; then
  echo "ERROR: gh is not authenticated. Run: gh auth login" >&2
  exit 1
fi

if [[ -n "$(git status --porcelain)" ]]; then
  echo "ERROR: Working tree has uncommitted changes. Commit or stash them before creating a release." >&2
  exit 1
fi

if ! git remote get-url origin >/dev/null 2>&1; then
  echo "ERROR: No git 'origin' remote is configured. Add one before publishing a GitHub release." >&2
  exit 1
fi

if [[ -z "$REPO" ]]; then
  ORIGIN_URL="$(git remote get-url origin)"
  REPO="$(printf '%s\n' "$ORIGIN_URL" | sed -E 's#^https?://github\.com/##; s#^git@github\.com:##; s#\.git$##')"
  if [[ "$REPO" == "$ORIGIN_URL" || "$REPO" != */* ]]; then
    echo "ERROR: Could not infer GitHub owner/repo from origin ($ORIGIN_URL). Pass --repo <owner/repo>." >&2
    exit 1
  fi
fi

echo "==> Ensuring tag $TAG exists on origin"
if git rev-parse "$TAG" >/dev/null 2>&1; then
  git push origin "$TAG"
else
  git tag -a "$TAG" -m "Release $TAG"
  git push origin "$TAG"
fi

echo "==> Creating or updating GitHub release $TAG in $REPO"
if gh release view "$TAG" --repo "$REPO" >/dev/null 2>&1; then
  gh release upload "$TAG" "$PACKAGE_FILE" --repo "$REPO" --clobber
  gh release edit "$TAG" --repo "$REPO" --title "$TITLE" --notes-file "$NOTES_FILE"
else
  CREATE_ARGS=(release create "$TAG" "$PACKAGE_FILE" --repo "$REPO" --title "$TITLE" --notes-file "$NOTES_FILE")
  if [[ "$DRAFT" == "true" ]]; then
    CREATE_ARGS+=(--draft)
  fi
  gh "${CREATE_ARGS[@]}"
fi

echo ""
echo "DONE"
echo "Version: $VERSION"
echo "Tag:     $TAG"
echo "Package: $PACKAGE_FILE"
echo "Repo:    $REPO"
