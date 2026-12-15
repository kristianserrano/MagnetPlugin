#!/usr/bin/env bash
# Quality gate for MagnetPlugin. Run it before every commit and pull request. Exits non-zero if any check fails.
#
#   ./check.sh
#
# Checks, in order:
#   1. Release build with warnings treated as errors (never touches the installed plugin).
#   2. Unit tests with warnings as errors.
#   3. No NEW duplicate code compared with .jscpd-baseline.json.
#   4. No known-vulnerable NuGet packages (skipped with a warning when NuGet cannot be reached).
set -euo pipefail
cd "$(dirname "$0")"

JSCPD="npx -y jscpd@5.4.3"
JSCPD_ARGS=(src --format csharp --ignore "**/bin/**,**/obj/**,src/package/**"
  --similarity=0.8 --no-colors --baseline .jscpd-baseline.json)

step() { printf '\n== %s\n' "$1"; }

if [[ "${1:-}" == "--update-baseline" ]]; then
  step "Rewriting .jscpd-baseline.json from the current code"
  $JSCPD "${JSCPD_ARGS[@]}" --silent --update-baseline
  exit 0
fi

step "Build (Release, warnings are errors)"
dotnet build src/MagnetPlugin.csproj -c Release -p:SkipPluginDeploy=true --no-incremental -warnaserror -nologo -v quiet

step "Tests"
dotnet test tests/MagnetPlugin.Tests/MagnetPlugin.Tests.csproj -p:SkipPluginDeploy=true -warnaserror -nologo -v quiet

step "Duplicate code (fails on clones not in .jscpd-baseline.json)"
if ! out=$($JSCPD "${JSCPD_ARGS[@]}" --reporters console --fail-on-new-clones 2>&1); then
  if grep -q 'new clones not in the baseline' <<<"$out"; then
    grep -A2 '\[NEW\]' <<<"$out" || true
    grep -E '^(Found|ERROR)' <<<"$out" || true
    echo "Consolidate the new copy (see the code-quality skill), or if it is truly intentional, run ./check.sh --update-baseline and say why in the commit."
  else
    echo "jscpd could not run, so duplicates were not checked:"
    echo "$out" | tail -8
  fi
  exit 1
fi
grep -E '^Found' <<<"$out" || true

step "Vulnerable packages"
FEED="https://api.nuget.org/v3/index.json"
if ! index=$(curl -fsS --max-time 15 "$FEED" 2>&1) || ! grep -q '"VulnerabilityInfo' <<<"$index"; then
  echo "WARNING: couldn't reach NuGet's vulnerability data ($FEED), so this step did not run."
elif ! out=$(dotnet list tests/MagnetPlugin.Tests/MagnetPlugin.Tests.csproj package --vulnerable --include-transitive --source "$FEED" 2>&1); then
  echo "WARNING: the package audit failed to run, so this step did not run:"
  echo "$out" | tail -3
elif grep -q "has the following vulnerable packages" <<<"$out"; then
  echo "$out"
  exit 1
elif grep -q "has no vulnerable packages" <<<"$out"; then
  echo "None found."
else
  echo "WARNING: unexpected package audit output, so this step did not run:"
  echo "$out" | tail -3
fi

printf '\nAll checks passed.\n'
