#!/bin/bash
# Lay out astra-gi.zip, the one file Astra installs from this repository's GitHub release: the
# foundation's own zip as tools/fetch.sh unpacked it (BepInEx, Doorstop's winhttp.dll and
# doorstop_config.ini, the foundation in BepInEx/plugins/Astra/, their licences), plus this
# plugin in BepInEx/plugins/AstraRepo/, this repository's astra-gi.toml, astra/ (what its
# [integration.link] names) and its LICENSE.
#
# Usage: bash tools/fetch.sh && dotnet build -c Release && bash tools/make-astra-gi.sh
#   ASTRA_BUILD_DIR=<dir>  this plugin's build made elsewhere (-p:BaseOutputPath); default bin/Release/<tfm>
set -euo pipefail
cd "$(dirname "$0")/.."

NAME=AstraRepo
TFM=$(sed -n 's:.*<TargetFramework>\(.*\)</TargetFramework>.*:\1:p' "$NAME.csproj" | head -1)
BUILD=${ASTRA_BUILD_DIR:-bin/Release/$TFM}
FOUNDATION=foundation/unpacked

for need in "$FOUNDATION/BepInEx/plugins/Astra/Astra.Unity.dll" "$FOUNDATION/doorstop_config.ini" "$BUILD/$NAME.dll" "$BUILD/astra-item.json" astra-gi.toml astra/context.json astra/SKILL.md LICENSE; do
  [ -f "$need" ] || { echo "make-astra-gi.sh: missing $need: run tools/fetch.sh and 'dotnet build -c Release' first" >&2; exit 1; }
done

OUT=$(mktemp -d)
trap 'rm -rf "$OUT"' EXIT
cp -r "$FOUNDATION/." "$OUT/"
rm -f "$OUT/astra-gi.toml"          # the foundation's own manifest: this repository's replaces it
mkdir -p "$OUT/BepInEx/plugins/$NAME" "$OUT/licenses"
cp "$BUILD/$NAME.dll" "$BUILD/astra-item.json" "$OUT/BepInEx/plugins/$NAME/"
cp astra-gi.toml "$OUT/astra-gi.toml"
# The foundation this zip carries, named as its own manifest names it, so the two never differ. Astra
# may then put a newer release of it (the same major version) in its place, with no release here.
{ printf '\n[integration.foundation]\n'; grep -E '^(id|version|engine) = ' "$FOUNDATION/astra-gi.toml"; } >> "$OUT/astra-gi.toml"
cp -r astra "$OUT/astra"               # Astra Link's schemas and skill, which [integration.link] names
cp LICENSE "$OUT/licenses/$NAME-LICENSE.txt"

rm -f astra-gi.zip
if command -v zip >/dev/null; then
  ( cd "$OUT" && zip -qr - . ) > astra-gi.zip
else
  # No zip (Git Bash on Windows): Python's zipfile, the same layout. `py` is the Windows launcher;
  # python3 there may be the Store's stub, which runs nothing.
  PY=$(command -v python3 >/dev/null && python3 -c 'pass' 2>/dev/null && echo python3 || echo py)
  "$PY" - "$OUT" astra-gi.zip <<'PYEOF'
import os, sys, zipfile
root, out = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for d, _, files in sorted(os.walk(root)):
        for f in sorted(files):
            p = os.path.join(d, f)
            z.write(p, os.path.relpath(p, root).replace(os.sep, "/"))
PYEOF
fi
echo "wrote $(pwd)/astra-gi.zip (sha256 $(sha256sum astra-gi.zip | cut -c1-16)…)"
