#!/bin/zsh: builds the per-user Windows installer, Ogive-<version>-setup-win-x64.exe, into a scratch folder
# (never dist/: no packaging in this round), checks what it holds, and runs its install and uninstall on this machine in
# --simulate (a test folder, a registry kept as JSON). The test on Windows itself is.
#   zsh packaging/setup.sh <scratch folder>: every step that can fail stops the script with a line on stderr saying which
# (fail), a pipe fails when any part of it does, and the end prints "setup: all checks passed" before the exe's path.
setopt pipe_fail
here="${0:A:h}"; root="${here:h}"
fail() { echo "setup: $*" >&2; exit 1; }
out="${1:?usage: setup.sh <scratch folder>}"
GmpRoot="${GmpRoot:-$root/../GRT}"
GmpRoot="${GmpRoot:A}/"
[ -f "${GmpRoot}tools/dotnet-env.sh" ] || { echo "GmpRoot: no GMP checkout at $GmpRoot" >&2; exit 1; }
. "${GmpRoot}tools/dotnet-env.sh" || exit 1
version=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' "$root/src/Ogive/Ogive.csproj")
mkdir -p "$out" || exit 1
out="${out:A}"
work="$out/setup-work"
rm -rf "$work" || exit 1
mkdir -p "$work" || exit 1

# 1. the portable build, as package.sh makes it, unpacked
# package.sh prints the binary zip, then the source zip
# The commits package.sh zipped the source of; the handlers and the installer below must build from them too
commits=$(python3 "$here/source_zip.py" commits "$root" "$GmpRoot") || fail "commit Ogive's and GMP's changes first"
made=$(zsh "$here/package.sh" win-x64 "$work") || fail "package.sh failed"
zip=${${(f)made}[1]}; srczip=${${(f)made}[2]}
[ -f "$zip" ] && [ -f "$srczip" ] || fail "package.sh did not make both the zip and the source zip"
(cd "$work" && unzip -q "$zip") || fail "cannot unzip $zip"
rm -f "$zip"
# 2. the Explorer handlers beside it (framework-dependent: a COM server cannot be self-contained)
dotnet publish "$root/src/Ogive.ShellEx" -c Release -r win-x64 "-p:GmpRoot=$GmpRoot" -p:DebugType=none -p:DebugSymbols=false \
  -o "$work/Ogive/Explorer" -v q --nologo || fail "the Explorer handlers did not build"
find "$work/Ogive/Explorer" \( -name '*.pdb' -o -name '*.db' -o -name '*.secret' \) -delete || fail "cannot clean the Explorer folder"
# The notices again, now for the handlers' packages as well as Ogive's
python3 "$here/notices.py" "$work/Ogive/THIRD-PARTY-NOTICES.txt" "$work/Ogive/Ogive.deps.json" "$work/Ogive/Explorer/Ogive.ShellEx.deps.json" \
  || fail "the notices could not be made"
# 3. the installer program: one file, the runtime inside
dotnet publish "$root/src/Ogive.Setup" -c Release -r win-x64 --self-contained -p:RuntimeFrameworkVersion="${NET_RUNTIME:-10.0.16}" -p:PublishSingleFile=true \
  -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false \
  -o "$work/setup" -v q --nologo || fail "OgiveSetup did not build"
[ -f "$work/setup/OgiveSetup.exe" ] || { echo "setup: OgiveSetup.exe was not made" >&2; exit 1; }
now=$(python3 "$here/source_zip.py" commits "$root" "$GmpRoot") || fail "Ogive's or GMP's files changed during the build"
[ "$now" = "$commits" ] || fail "Ogive's or GMP's commit moved during the build ($commits then, $now now)"
# 4. the build zipped and appended (Payload.cs: the zip, its length as 8 bytes little-endian, then OGIVEPK1)
(cd "$work" && rm -f build.zip && zip -qry build.zip Ogive) || fail "cannot zip the build"
exe="$out/Ogive-$version-setup-win-x64.exe"
python3 - "$work/setup/OgiveSetup.exe" "$work/build.zip" "$exe" <<'E'
import struct, sys
program, build, out = sys.argv[1:]
data = open(build, 'rb').read()
with open(out, 'wb') as f:
    f.write(open(program, 'rb').read()); f.write(data); f.write(struct.pack('<q', len(data))); f.write(b'OGIVEPK1')
E
[ $? = 0 ] || fail "cannot append the build to the setup exe"

# 5. what it holds, and what it must not
list=$(unzip -Z1 "$work/build.zip") || fail "cannot list build.zip"
# The licence, the notices and GMP's notice are installed beside Ogive.exe
for need in Ogive/Ogive.exe Ogive/Ogive.dll Ogive/Loads/ "Ogive/READ ME.txt" "Ogive/Explorer/Ogive.ShellEx.comhost.dll" \
    "Ogive/Explorer/Ogive.ShellEx.dll" "Ogive/Explorer/Ogive.ShellEx.runtimeconfig.json" "Ogive/Explorer/Grt.Core.dll" "Ogive/Explorer/Grt.Engine.dll" \
    Ogive/LICENSE.txt Ogive/THIRD-PARTY-NOTICES.txt Ogive/GMP-NOTICE.txt; do
  print -r -- "$list" | grep -qxF "$need" || fail "$need is missing from the build"
done
# One must-not list, package.sh's own bad= line, read from there (it had its own, shorter one)
must_not=$(sed -n "s/^bad=.*grep -i -E '\\(.*\\)')\$/\\1/p" "$here/package.sh")
[ -n "$must_not" ] || fail "cannot read the must-not list from package.sh"
# GMP's Database folder is let through where package.sh lets it through on Windows (its own allowed line)
allowed=$(sed -n "s/^  \*) allowed='\(.*\)' ;;\$/\\1/p" "$here/package.sh")
[ -n "$allowed" ] || fail "cannot read the Windows build's allowed list from package.sh"
bad=$(print -r -- "$list" | grep -v -E "$allowed" | grep -i -E "$must_not")
[ -z "$bad" ] || { echo "setup: the build holds files it should not:" >&2; print -r -- "$bad" >&2; exit 1; }
grep -q '"rollForward": "LatestMajor"' "$work/Ogive/Explorer/Ogive.ShellEx.runtimeconfig.json" || fail "the handlers do not roll forward"
LC_ALL=C grep -a -q 'asInvoker' "$work/setup/OgiveSetup.exe" || fail "the manifest does not say asInvoker"
if LC_ALL=C grep -a -q -i -E 'https?://[a-z0-9.-]*(update|release|version)' "$work/setup/OgiveSetup.exe" "$work/Ogive/Explorer/Ogive.ShellEx.dll"; then
  fail "an update address is in the installer"
fi

# 6. install, upgrade and uninstall on this machine, in a test folder (the same code as on Windows, the registry as JSON)
dotnet build "$root/src/Ogive.Setup" -c Release -o "$work/setup-here" -v q --nologo || fail "OgiveSetup did not build for this machine"
sim="$work/simulate"
mkdir -p "$sim/dotnet/shared/Microsoft.NETCore.App/8.0.11" || exit 1
run() { dotnet "$work/setup-here/OgiveSetup.dll" --simulate "$exe" "$sim" "$@"; }
run install || fail "install failed"
folder="$sim/LocalAppData/Programs/Ogive"
for f in Ogive.exe "Uninstall Ogive.exe" install-list.json Explorer/Ogive.ShellEx.comhost.dll LICENSE.txt THIRD-PARTY-NOTICES.txt GMP-NOTICE.txt; do
  [ -f "$folder/$f" ] || fail "install did not write $f"
done
[ -d "$folder/Loads" ] || fail "install did not make Loads"
[ -f "$sim/StartMenu/Programs/Ogive.lnk" ] || fail "no Start menu shortcut"
uninstaller_size=$(stat -f %z "$folder/Uninstall Ogive.exe"); program_size=$(stat -f %z "$work/setup/OgiveSetup.exe")
[ "$uninstaller_size" = "$program_size" ] || fail "the uninstaller still carries the build"
python3 - "$sim/registry.json" "$folder" <<'E' || fail "the registry after install is wrong"
import json, sys
reg, folder = json.load(open(sys.argv[1])), sys.argv[2]
k = {key.lower(): v for key, v in reg.items()}
def get(key, name=''): return k.get(key.lower(), {}).get(name)
u = r'Software\Microsoft\Windows\CurrentVersion\Uninstall\Ogive'
assert get(u, 'InstallLocation') == folder, 'uninstall entry'
assert get(u, 'UninstallString', ).endswith('--uninstall'), 'uninstall string'
assert get(r'Software\Classes\.grtload') == 'Ogive.grtload' and get(r'Software\Classes\.gmpload') == 'Ogive.grtload', 'file types'
assert any(key.endswith(r'\inprocserver32') and v.get('', '').endswith('Ogive.ShellEx.comhost.dll') for key, v in k.items()), 'handlers'
assert all(key.startswith('software') for key in k), 'only HKCU Software'
print('setup: registry after install checks out,', len(reg), 'keys')
E
data="$sim/AppData/Ogive"
mkdir -p "$data" && print '{}' > "$data/prefs.json" || exit 1
print 'mine' > "$folder/Loads/mine.grtload"
run install || fail "the upgrade over itself failed"
run uninstall | tee "$work/uninstall.txt" || fail "uninstall failed"
[ -f "$data/prefs.json" ] || fail "the uninstall removed the settings without a yes"
[ "$(cat "$folder/Loads/mine.grtload")" = mine ] || fail "the uninstall removed the user's load"
left=$(cd "$folder" && find . -mindepth 1 | sort | tr '\n' ' ')
[ "$left" = "./Loads ./Loads/mine.grtload " ] || fail "left after uninstall: $left"
[ ! -e "$sim/StartMenu/Programs/Ogive.lnk" ] || fail "the shortcut is still there"
python3 - "$sim/registry.json" <<'E' || fail "the registry after uninstall is not clean"
import json, sys
reg = json.load(open(sys.argv[1]))
left = [k for k, v in reg.items() if v]
assert not left, 'registry values left: %s' % left
print('setup: registry after uninstall is clean')
E
# This step failed. With no install list and no Ogive.exe left in the folder, the
# uninstaller is a stray copy: it says the install is damaged (exit 2) and does not offer the settings, which belong to
# an install somewhere else. So the settings stay here, and the "remove settings" path is checked on a real install below.
run uninstall --remove-data > "$work/uninstall-stray.txt"; code=$?
[ $code = 2 ] || fail "a stray uninstaller exited $code, not 2"
[ -f "$data/prefs.json" ] || fail "a stray uninstaller removed the settings"
# 7. "also remove the settings" removes this install's settings and recent list (prefs.json) and
# nothing else: another profile's loads and keys, a sealed pack, the profile list and the default profile's books stay
run install >/dev/null || fail "the install for the settings check failed"
mkdir -p "$data/profiles/range1/Loads" || exit 1
print 'r1' > "$data/profiles/range1/Loads/my-load.grtload"; print '{}' > "$data/profiles/range1/prefs.json"
print 'sealed' > "$data/profiles/bench.locked"; print '[]' > "$data/profiles.json"; print '[]' > "$data/rifles.json"
run uninstall --remove-data > "$work/uninstall-data.txt" || fail "uninstall --remove-data failed"
grep -q '^ask: Also remove' "$work/uninstall-data.txt" || fail "uninstall --remove-data did not ask about the settings"
[ ! -e "$data/prefs.json" ] || fail "--remove-data kept the settings"
for f in profiles/range1/Loads/my-load.grtload profiles/range1/prefs.json profiles/bench.locked profiles.json rifles.json; do
  [ -f "$data/$f" ] || fail "--remove-data removed $f, which is not this install's settings"
done
rm -rf "$work/Ogive" "$work/setup-here" "$work/build.zip"
# The source zip goes beside the installer (it is the release's own source, GPL-3.0 section 6)
src="$out/Ogive-$version-source.zip"
mv -f "$srczip" "$src" || fail "cannot put the source zip beside the installer"
unzip -Z1 "$src" | grep -qxF BUILDING.txt || fail "the source zip has no BUILDING.txt"
[ -f "$exe" ] && [ -s "$src" ] || fail "the installer or the source zip is missing"
echo "setup: all checks passed" >&2
echo "$exe"
echo "$src"
