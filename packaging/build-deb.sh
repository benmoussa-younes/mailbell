#!/bin/sh
set -eu

here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
repo=$(dirname -- "$here")

version=$(sed -n 's/.*<VersionPrefix[^>]*>\([^<]*\)<\/VersionPrefix>.*/\1/p' "$repo/Directory.Build.props" | head -1)
[ -n "$version" ] || { echo "VersionPrefix not found in Directory.Build.props" >&2; exit 1; }

core="$repo/build-dependencies/core"
[ -f "$core/src/Core/Core.csproj" ] || {
    echo "Core is missing: run tools/scripts/binaries/core-dependency.scs" >&2
    exit 1
}

command -v dotnet >/dev/null 2>&1 || { echo "dotnet is missing" >&2; exit 1; }
command -v dpkg-deb >/dev/null 2>&1 || { echo "dpkg-deb is missing (install dpkg-dev)" >&2; exit 1; }

export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1

stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
pkg="$stage/pkg"
mkdir -p "$pkg/DEBIAN" "$pkg/usr/lib/mailbell" "$pkg/usr/bin" \
    "$pkg/usr/share/applications" "$pkg/usr/share/icons/hicolor/scalable/apps" \
    "$pkg/usr/share/doc/mailbell" "$pkg/usr/share/man/man1" \
    "$pkg/usr/share/lintian/overrides"

dotnet publish "$repo/src/Mailbell.App/Mailbell.App.csproj" \
    -c Release -r linux-x64 -p:DebugType=none -o "$pkg/usr/lib/mailbell"

find "$pkg/usr/lib/mailbell" -type f \( -name '*.dbg' -o -name '*.pdb' -o -name '*.xml' \) -delete
if command -v strip >/dev/null 2>&1; then
    strip --strip-unneeded "$pkg/usr/lib/mailbell/libSkiaSharp.so" "$pkg/usr/lib/mailbell/libHarfBuzzSharp.so" 2>/dev/null || true
fi

ln -s ../lib/mailbell/mailbell "$pkg/usr/bin/mailbell"

cp "$repo/packaging/mailbell.desktop" "$pkg/usr/share/applications/"
cp "$repo/packaging/icons/mailbell.svg" "$pkg/usr/share/icons/hicolor/scalable/apps/"

cp "$repo/NOTICE" "$repo/THIRD-PARTY" "$pkg/usr/share/doc/mailbell/"
cp "$repo/SECURITY.md" "$pkg/usr/share/doc/mailbell/"
cp "$repo/LICENSES/GPL-3.0-or-later.txt" "$repo/LICENSES/LGPL-3.0-or-later.txt" "$repo/LICENSES/CC-BY-SA-4.0.txt" "$pkg/usr/share/doc/mailbell/"
cp "$repo/packaging/debian/copyright" "$pkg/usr/share/doc/mailbell/copyright"
cp "$repo/packaging/debian/mailbell.lintian-overrides" "$pkg/usr/share/lintian/overrides/mailbell"
gzip -9 -n -c "$repo/packaging/debian/mailbell.1" > "$pkg/usr/share/man/man1/mailbell.1.gz"
gzip -9 -n -c "$repo/packaging/debian/changelog" > "$pkg/usr/share/doc/mailbell/changelog.Debian.gz"

installed_size=$(du -sk "$pkg" | cut -f1)
cat > "$pkg/DEBIAN/control" <<CONTROL
Package: mailbell
Version: $version-1
Architecture: amd64
Maintainer: Younes Benmoussa <younes.benmoussa@bit-crafts.com>
Installed-Size: $installed_size
Depends: libc6, libfontconfig1, libfreetype6, libx11-6, libice6, libsm6, libxext6, libxrandr2, libxi6, libxcursor1
Section: net
Priority: optional
Homepage: https://github.com/benmoussa-younes/mailbell
Description: desktop and command-line reader for local mbox and Maildir mail
 Mail Bell is a lightweight desktop viewer and headless command-line reader
 for local mbox and Maildir mail on Debian. It discovers system and home
 mailboxes, lists, searches and reads messages, renders their text as plain
 text and remembers read and hidden state in an owner-only state file.
 .
 Mail files are never locked or rewritten, Maildir files are never moved or
 renamed, the application runs unprivileged, never sends mail and never uses
 the network. The CLI runs without a display; new unread mail raises one
 session-bus notification per source after the first baseline scan.
CONTROL

find "$pkg" -type d -exec chmod 0755 {} +
find "$pkg" -type f -exec chmod 0644 {} +
chmod 0755 "$pkg/usr/lib/mailbell/mailbell"

(
    cd "$pkg"
    find usr -type f -print0 | sort -z | xargs -0 md5sum > DEBIAN/md5sums
)

mkdir -p "$repo/artifacts"
deb="$repo/artifacts/mailbell_${version}-1_amd64.deb"
rm -f "$deb"
dpkg-deb --build --root-owner-group "$pkg" "$deb"
echo "Built $deb"
