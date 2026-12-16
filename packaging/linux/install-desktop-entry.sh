#!/bin/sh
# Adds PSA Scan to your applications menu, with its icon, for your user only (no sudo).
# Run it from the unzipped PSA Scan folder:   ./install-desktop-entry.sh
# Remove the menu entry again:                ./install-desktop-entry.sh --remove
# If you move the PSA Scan folder, run it again so the menu points at the new place.
set -eu

here=$(cd "$(dirname "$0")" && pwd)
data="${XDG_DATA_HOME:-$HOME/.local/share}"
entry="$data/applications/psa-scan.desktop"
icon="$data/icons/hicolor/512x512/apps/psa-scan.png"

if [ "${1:-}" = "--remove" ]; then
    rm -f "$entry" "$icon"
    echo "PSA Scan removed from the applications menu."
    exit 0
fi

if [ ! -x "$here/PsaScan" ]; then
    chmod +x "$here/PsaScan"
fi

mkdir -p "$(dirname "$entry")" "$(dirname "$icon")"
cp "$here/psascan.png" "$icon"
cat > "$entry" <<EOF
[Desktop Entry]
Type=Application
Name=PSA Scan
Comment=Open-source diagnostics for Citroën and Peugeot
Exec="$here/PsaScan"
Path=$here
Icon=psa-scan
Terminal=false
Categories=Utility;
StartupWMClass=PsaScan
EOF

# Refresh the menu and icon caches where the tools exist; harmless if they don't.
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$data/applications" >/dev/null 2>&1 || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q "$data/icons/hicolor" >/dev/null 2>&1 || true

echo "PSA Scan added to the applications menu."
