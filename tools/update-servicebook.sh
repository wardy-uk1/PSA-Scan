#!/usr/bin/env bash
# Copies ServiceBook's Windows screens into servicebook/, laid out the way ServiceBook's own
# windows/scripts/copy-shared.js lays them out. PSA Scan's Docs page runs them in WebView2.
#   tools/update-servicebook.sh            clone the latest ServiceBook and copy it
#   tools/update-servicebook.sh <checkout> copy from an existing ServiceBook checkout
# Only ServiceBook's own code and its small model list are copied: no Citroën documentation.
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
src="${1:-}"
if [ -z "$src" ]; then
  src="$(mktemp -d)"
  trap 'rm -rf "$src"' EXIT
  git clone --depth 1 https://github.com/wardy-uk1/Citroen-ServiceBook "$src"
fi
out="$here/servicebook"
rm -rf "$out"
mkdir -p "$out/shared/vin" "$out/shared/catalog"
cp -r "$src/windows/app/." "$out/"
cp -r "$src/shared/renderer" "$out/shared/renderer"
cp "$src/shared/vin/rules.json" "$out/shared/vin/rules.json"
cp "$src/data/vehicles.json" "$out/shared/catalog/vehicles.json"
cp "$src/data/manifest.json" "$out/shared/catalog/manifest.json"
cp "$src/data/dict/en_GB.json" "$out/shared/catalog/en_GB.json"
commit="$(git -C "$src" rev-parse HEAD)"
version="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' "$src/windows/package.json" | head -1)"
cat > "$out/SOURCE.md" <<MD
# ServiceBook screens (copied, do not edit here)

Copied from [wardy-uk1/Citroen-ServiceBook](https://github.com/wardy-uk1/Citroen-ServiceBook)
by \`tools/update-servicebook.sh\`.

- ServiceBook version: $version
- Commit: $commit

Change ServiceBook in its own repository, then run the script again. PSA Scan's own glue
(the \`window.sbHost\` bridge) lives in \`src/PsaScan.App/Docs/\`.
MD
echo "$version" > "$out/VERSION"
echo "Copied ServiceBook $version ($commit) into servicebook/"
