#!/usr/bin/env bash
# Builds StalkerGammaGui-x86_64.AppImage:
# self-contained dotnet publish -> fetch external binaries -> AppDir -> appimagetool
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
APPDIR="$ROOT/packaging/StalkerGammaGui.AppDir"
PUBLISH="$ROOT/publish"
OUT="$ROOT/StalkerGammaGui-x86_64.AppImage"

# Empty means the Version in Directory.Build.props, so a local build reports the real version.
# CI passes the tag's version for releases.
VERSION="${VERSION:-}"

# Only usr/bin is generated; usr/share (AppStream metainfo, menu entry link) is checked in.
rm -rf "$PUBLISH" "$APPDIR/usr/bin"
# InvariantGlobalization is set in the project file, so this build and dev runs format alike.
dotnet publish "$ROOT/src/StalkerGamma.Gui/StalkerGamma.Gui.csproj" \
    -c Release -r linux-x64 --self-contained -o "$PUBLISH" \
    ${VERSION:+"-p:Version=$VERSION"}
rm -f "$PUBLISH"/*.pdb

"$ROOT/scripts/setup-deps.sh" "$PUBLISH"

mkdir -p "$APPDIR/usr/bin"
cp -r "$PUBLISH"/. "$APPDIR/usr/bin/"

# Pinned to a versioned release (not the rolling "continuous" one, which is re-published in place
# and broke this pin). If the check fails, the asset changed under a fixed tag: investigate, don't
# just bump the hash (a failed build is the point — it stops a silently-swapped tool from shipping).
APPIMAGETOOL_VERSION="1.9.1"
APPIMAGETOOL="$ROOT/appimagetool-x86_64.AppImage"
APPIMAGETOOL_SHA256="ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0"
if [[ ! -x "$APPIMAGETOOL" ]]; then
    curl -fLo "$APPIMAGETOOL" \
        "https://github.com/AppImage/appimagetool/releases/download/${APPIMAGETOOL_VERSION}/appimagetool-x86_64.AppImage"
    actual="$(sha256sum "$APPIMAGETOOL" | cut -d' ' -f1)"
    if [[ "$actual" != "$APPIMAGETOOL_SHA256" ]]; then
        echo "ERROR: appimagetool checksum mismatch (expected $APPIMAGETOOL_SHA256, got $actual)" >&2
        rm -f "$APPIMAGETOOL"
        exit 1
    fi
    chmod +x "$APPIMAGETOOL"
fi

# The metainfo is checked offline here. appimagetool's own check (-n turns it off) uses the host's
# appstreamcli with network checks, which fails offline and whenever the screenshot URL isn't on
# main yet.
if command -v appstreamcli >/dev/null; then
    appstreamcli validate-tree --no-net "$APPDIR"
fi

# APPIMAGE_EXTRACT_AND_RUN lets appimagetool run without FUSE (CI runners, containers).
APPIMAGE_EXTRACT_AND_RUN=1 "$APPIMAGETOOL" -n "$APPDIR" "$OUT"
chmod +x "$OUT"
echo "Built: $OUT"
