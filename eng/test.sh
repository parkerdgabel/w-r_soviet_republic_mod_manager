#!/usr/bin/env bash
# Runs every test project. The projects use xunit.v3 on Microsoft.Testing.Platform, so each one
# is an executable: "dotnet run" is the test runner.
#
#   eng/test.sh [configuration]      (default: Debug)
#
# Build first (dotnet build WrsrModManager.Portable.slnf -c <configuration>).
set -euo pipefail
configuration="${1:-Debug}"
root="$(cd "$(dirname "$0")/.." && pwd)"
failed=0
for project in "$root"/tests/*.Tests; do
  echo "::group::$(basename "$project")"
  if ! dotnet run --project "$project" --configuration "$configuration" --no-build; then
    failed=1
  fi
  echo "::endgroup::"
done
exit "$failed"
