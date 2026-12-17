#!/usr/bin/env bash
# Builds the release archive of wrmm for Linux.
#
#   eng/package.sh <version> <linux-x64|linux-arm64> [output folder]
#
# Writes <output>/wrmm-<version>-<runtime>.tar.gz containing the single-file wrmm, the licence
# and the third-party notices. The default output folder is artifacts/release.
set -euo pipefail

usage="usage: eng/package.sh <version> <linux-x64|linux-arm64> [output folder]"
version="${1:?$usage}"
runtime="${2:?$usage}"
root="$(cd "$(dirname "$0")/.." && pwd)"
output="${3:-$root/artifacts/release}"

case "$runtime" in
  linux-x64 | linux-arm64) ;;
  *) echo "Unsupported runtime '$runtime' (use linux-x64 or linux-arm64; Windows builds are made by eng/package.ps1)." >&2; exit 2 ;;
esac

name="wrmm-$version-$runtime"
stage="$root/artifacts/stage"
publish="$stage/publish-$runtime"
rm -rf "${stage:?}/$name" "${publish:?}"
mkdir -p "$stage/$name" "$output"

dotnet publish "$root/src/Wrsr.ModManager.Cli" --configuration Release --runtime "$runtime" --self-contained \
  -p:PublishSingleFile=true -p:Version="$version" --output "$publish"

cp "$publish/wrmm" "$stage/$name/wrmm"
chmod 755 "$stage/$name/wrmm"
cp "$root/LICENSE" "$root/LICENSE-EXCEPTION.md" "$root/THIRD-PARTY-NOTICES.md" "$stage/$name/"

tar -C "$stage" -czf "$output/$name.tar.gz" "$name"
echo "Wrote $output/$name.tar.gz"
