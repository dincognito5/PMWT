#!/bin/sh
# Builds the Debian/Ubuntu package dist-linux/pmwt_<version>_amd64.deb:
#   /opt/pmwt/                 the program (self-contained, single file), its report font and the manual
#   /usr/bin/pmwt              launcher
#   /usr/share/applications/   menu entry, with its icon in /usr/share/icons
# Usage (on Linux or in WSL, from anywhere):  sh tools/package/build-deb.sh [--skip-publish]
# Needs dpkg-deb, and the .NET 10 SDK to publish. Without it (e.g. in WSL), publish to publish-linux on Windows first
# (see README) and pass --skip-publish.
set -eu

root=$(cd "$(dirname "$0")/../.." && pwd)
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -1)
echo "PMWT $version"

if [ "${1:-}" != "--skip-publish" ]; then
    # A fresh folder: publishing over an earlier one can leave out files it considers up to date.
    rm -rf "$root/publish-linux" "$root/src/TickScope.Desktop/obj/Release"
    set -- publish src/TickScope.Desktop -c Release -r linux-x64 --self-contained \
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish-linux
    command -v dotnet >/dev/null || {
        echo "dotnet was not found: install the .NET 10 SDK, or publish on Windows and use --skip-publish." >&2; exit 1; }
    (cd "$root" && dotnet "$@")
fi
[ -f "$root/publish-linux/PMWT" ] || { echo "publish-linux/PMWT is missing." >&2; exit 1; }

# Built in Linux's own file system: on a Windows drive (WSL) files can't be given Linux owners and permissions.
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
pkg="$work/pmwt"
mkdir -p "$pkg/DEBIAN" "$pkg/opt/pmwt/manual" "$pkg/usr/bin" "$pkg/usr/share/applications" "$pkg/usr/share/icons/hicolor/256x256/apps"
install -m 644 "$root/src/TickScope.Desktop/Assets/pmwt.png" "$pkg/usr/share/icons/hicolor/256x256/apps/pmwt.png"

install -m 755 "$root/publish-linux/PMWT" "$pkg/opt/pmwt/PMWT"
install -m 644 "$root/publish-linux/QuestPDF.Fonts.Lato.br" "$root/LICENSE.md" "$pkg/opt/pmwt/"
# Debian keeps each package's licence in /usr/share/doc/<package>/copyright.
mkdir -p "$pkg/usr/share/doc/pmwt"
install -m 644 "$root/LICENSE.md" "$pkg/usr/share/doc/pmwt/copyright"
cp -r "$root/docs/manual/PMWT-Manual.html" "$root/docs/manual/images" "$pkg/opt/pmwt/manual/"
# The PDF is printed on Windows by build-package.ps1; include it when there is one made from the current manual.
[ "$root/dist/PMWT-Manual.pdf" -nt "$root/docs/manual/PMWT-Manual.html" ] && install -m 644 "$root/dist/PMWT-Manual.pdf" "$pkg/opt/pmwt/manual/"

cat > "$pkg/usr/bin/pmwt" <<'EOF'
#!/bin/sh
exec /opt/pmwt/PMWT "$@"
EOF
chmod 755 "$pkg/usr/bin/pmwt"

cat > "$pkg/usr/share/applications/pmwt.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=PMWT
GenericName=Watch timegrapher
Comment=Measure a mechanical watch's rate, amplitude and beat error with a microphone
Exec=pmwt
Icon=pmwt
Terminal=false
Categories=Utility;Audio;
Keywords=watch;timegrapher;timing;
EOF

size=$(du -sk "$pkg" | cut -f1)
cat > "$pkg/DEBIAN/control" <<EOF
Package: pmwt
Version: $version
Architecture: amd64
Maintainer: PMWT
Installed-Size: $size
Replaces: tickscope
Conflicts: tickscope
Depends: libpulse0, pulseaudio-utils, libx11-6, libice6, libsm6, libfontconfig1, libicu76 | libicu74 | libicu72 | libicu70
Section: utils
Priority: optional
Description: PMWT, the Poor Man's Watch Timegrapher (formerly TickScope)
 Measures a mechanical or tuning-fork watch's rate, amplitude and beat error
 from its sound, keeps a history per watch and prints timing reports.
 Records through PulseAudio or PipeWire.
EOF

find "$pkg" -type d -exec chmod 755 {} +
find "$pkg/opt/pmwt/manual" -type f -exec chmod 644 {} +
mkdir -p "$root/dist-linux"
deb="$root/dist-linux/pmwt_${version}_amd64.deb"
dpkg-deb --root-owner-group --build "$pkg" "$deb" >/dev/null
ls -l "$deb"
