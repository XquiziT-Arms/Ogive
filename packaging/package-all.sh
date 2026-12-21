#!/bin/zsh
# All four builds and the source zip once, into dist/ (or the folder given):
#   package-all.sh [out]  ->  Ogive-<v>-osx-arm64.zip, -osx-x64.zip, -linux-x64.zip, -win-x64.zip and -source.zip
# Each build is package.sh's; the Mac ones need macOS (codesign, ditto). The source zip comes with the last (Windows) build.
# OGIVE_SIGN_ID and OGIVE_NOTARY_PROFILE reach both Mac builds, each signed and
# notarized on its own; the Linux and Windows builds ignore them.
# First update.info, the small file the update check reads (packaging/update_info.py), from this version's
# docs/whats-new-<v>.md. Attach it to the GitHub release beside the zips, or the check keeps finding the last release.
here="${0:A:h}"; root="${here:h}"
out="${1:-$root/dist}"
version=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' "$root/src/Ogive/Ogive.csproj" | head -1)
python3 -I "$here/update_info.py" "$root/docs/whats-new-$version.md" "$version" "$out/update.info" \
  || { echo "package-all: update.info failed" >&2; exit 1; }
for rid in osx-arm64 osx-x64 linux-x64; do
  OGIVE_SOURCE=0 "$here/package.sh" "$rid" "$out" || { echo "package-all: $rid failed" >&2; exit 1; }
done
"$here/package.sh" win-x64 "$out" || { echo "package-all: win-x64 failed" >&2; exit 1; }
