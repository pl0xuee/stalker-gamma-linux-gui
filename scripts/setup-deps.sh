#!/usr/bin/env bash
# Fetches the external binaries the Stalker.Gamma engine needs and places them
# in the layout it expects (relative to the app executable):
#   <target>/libcurl-impersonate.so   <target>/cacert.pem   <target>/resources/7z.so
#
# Usage: scripts/setup-deps.sh [target-dir]
# Without a target they go to .deps/ in the repository (git-ignored). For `dotnet run`, copy them
# next to the built app; see "Building from source" in README.md.
# Idempotent: skips anything already present.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
TARGET="${1:-$ROOT/.deps}"
mkdir -p "$TARGET/resources"

CURL_IMPERSONATE_VERSION="v2.3.3"
SEVENZIP_VERSION="2606"
SEVENZIP_TAG="26.06"
# Pinned SHA-256 of the versioned artifacts. If a download fails verification, the upstream
# asset changed under a fixed version tag (tampering or re-release) — investigate, don't
# just bump the hash blindly.
CURL_IMPERSONATE_SHA256="5148bed592cd55ac6850634054d3a13233d4697cd36bb3147d026885fbfa4552"
# 7-Zip source tarball; hash matches the digest GitHub publishes for the 26.06 release asset.
SEVENZIP_SHA256="a4e374c8f864f51df48c2cfd0e1413ec3b2ea030deae852d6a655402ebb61ac4"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

verify_sha256() {
    local file="$1" expected="$2"
    local actual
    actual="$(sha256sum "$file" | cut -d' ' -f1)"
    if [[ "$actual" != "$expected" ]]; then
        echo "ERROR: checksum mismatch for $file" >&2
        echo "  expected $expected" >&2
        echo "  got      $actual" >&2
        exit 1
    fi
}

if [[ ! -f "$TARGET/libcurl-impersonate.so" ]]; then
    echo "==> libcurl-impersonate ${CURL_IMPERSONATE_VERSION}"
    curl -fLo "$WORK/curl.tar.gz" \
        "https://github.com/lexiforest/curl-impersonate/releases/download/${CURL_IMPERSONATE_VERSION}/libcurl-impersonate-${CURL_IMPERSONATE_VERSION}.x86_64-linux-gnu.tar.gz"
    verify_sha256 "$WORK/curl.tar.gz" "$CURL_IMPERSONATE_SHA256"
    tar -xzf "$WORK/curl.tar.gz" -C "$WORK"
    cp "$WORK/libcurl-impersonate.so.4.8.0" "$TARGET/libcurl-impersonate.so"
else
    echo "==> libcurl-impersonate.so present, skipping"
fi

if [[ ! -f "$TARGET/cacert.pem" ]]; then
    # Mozilla's CA bundle is a rolling file (curl.se refreshes it), so it is not hash-pinned:
    # pinning would break TLS whenever the bundle is legitimately rotated. HTTPS + curl's own
    # cert chain protect this download.
    echo "==> cacert.pem"
    curl -fLo "$TARGET/cacert.pem" "https://curl.se/ca/cacert.pem"
else
    echo "==> cacert.pem present, skipping"
fi

if [[ ! -f "$TARGET/resources/7z.so" ]]; then
    # The engine extracts in-process through the 7-Zip library. 7-Zip only publishes the 7zz
    # executable for Linux, so build 7z.so (all formats) from source, like upstream's
    # build/linux/Makefile: plain C/C++ build (the asm-optimized one needs asmc/uasm), and no
    # -Werror since newer gcc emits false-positive -Warray-bounds warnings in 7-Zip's sources.
    echo "==> 7-Zip ${SEVENZIP_VERSION} (building 7z.so from source; needs gcc, g++, make)"
    curl -fLo "$WORK/7z-src.tar.xz" "https://github.com/ip7z/7zip/releases/download/${SEVENZIP_TAG}/7z${SEVENZIP_VERSION}-src.tar.xz"
    verify_sha256 "$WORK/7z-src.tar.xz" "$SEVENZIP_SHA256"
    mkdir "$WORK/7zip"
    tar -xf "$WORK/7z-src.tar.xz" -C "$WORK/7zip"
    make -j"$(nproc)" -C "$WORK/7zip/CPP/7zip/Bundles/Format7zF" -f ../../cmpl_gcc.mak \
        CFLAGS_WARN_WALL="-Wall -Wextra" >"$WORK/7zip-build.log" 2>&1 \
        || { tail -n 50 "$WORK/7zip-build.log" >&2; echo "ERROR: building 7z.so failed" >&2; exit 1; }
    cp "$WORK/7zip/CPP/7zip/Bundles/Format7zF/b/g/7z.so" "$TARGET/resources/7z.so"
else
    echo "==> resources/7z.so present, skipping"
fi
# Older builds bundled the 7zz executable; the engine no longer uses it.
rm -f "$TARGET/resources/7zz"

echo "Done: dependencies in $TARGET"
