#!/bin/zsh
# Builds the Windows test build: dist/Ogive-<version>-win-x64.zip (self-contained, with GMP's Database folder), and beside it
# dist/Ogive-<version>-source.zip, the source of the same commit (GPL-3.0 section 6; source_zip.py).
#   package.sh [rid [out]]   rid: win-x64 (the default), osx-arm64, osx-x64 or linux-x64
# A Mac build is Ogive/Ogive.app (Info.plist from mac/Info.plist, Ogive.icns, signed ad hoc: no Developer ID, not
# notarized, unless OGIVE_SIGN_ID is set, below) with OgiveSelfTest beside it; a Linux build is the program folder
# with OgiveSelfTest, install.sh and Ogive.png. OGIVE_SOURCE=0 leaves the source zip out (package-all.sh makes it
# once). Mac builds need macOS (codesign, ditto).
# Every program zip carries the Database folder GMP ships (plain files, pictures), copied at
# package time from GMP's git-ignored bundled-database (tools/fetch-database.sh there); beside the program, where
# Database.ShippedFolder looks (inside Ogive.app on a Mac). The source zip never holds any of it (the must-not list)., Mac
# builds only: OGIVE_SIGN_ID="Developer ID Application: …" signs inside out with the hardened runtime, a timestamp and
# mac/Ogive.entitlements; with OGIVE_NOTARY_PROFILE (a notarytool keychain profile) as well, the zip is notarized, the ticket
# stapled and the zip made again. OGIVE_SIGN_TEST=1 signs the same way ad hoc, without a timestamp, for a dry run on a Mac
# with no certificate. None set: the ad hoc signature as before.
here="${0:A:h}"; root="${here:h}"
# GmpRoot is the GMP checkout the engine is built from (default: GRT beside this checkout). The SDK settings and
# the engine come from that one tree.
GmpRoot="${GmpRoot:-$root/../GRT}"
GmpRoot="${GmpRoot:A}/"
[ -f "${GmpRoot}tools/dotnet-env.sh" ] || { echo "GmpRoot: no GMP checkout at $GmpRoot" >&2; exit 1; }
. "${GmpRoot}tools/dotnet-env.sh" || exit 1
version=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' "$root/src/Ogive/Ogive.csproj")
rid="${1:-win-x64}"
case "$rid" in win-x64|osx-arm64|osx-x64|linux-x64) ;; *) echo "package: unknown rid $rid (win-x64, osx-arm64, osx-x64, linux-x64)" >&2; exit 1 ;; esac
out="${2:-$root/dist}"
# The signing settings are checked before the build, so a wrong one stops it at once (never a credential
# is printed: notarytool reads the Apple ID and password from the keychain profile itself)
sign_id="${OGIVE_SIGN_ID:-}"; notary="${OGIVE_NOTARY_PROFILE:-}"; sign_test="${OGIVE_SIGN_TEST:-0}"
case "$rid" in
  osx-*)
    # A mistyped dry-run value (yes, true) would quietly give a plain ad hoc build
    case "$sign_test" in ''|0|1) ;; *) echo "package: OGIVE_SIGN_TEST must be 1 (the dry run), 0 or unset" >&2; exit 1 ;; esac
    [ -n "$sign_id" ] && [ "$sign_test" = 1 ] && { echo "package: set OGIVE_SIGN_ID or OGIVE_SIGN_TEST=1, not both" >&2; exit 1; }
    [ -n "$notary" ] && [ -z "$sign_id" ] && { echo "package: OGIVE_NOTARY_PROFILE needs OGIVE_SIGN_ID (Apple notarizes only a Developer ID signature)" >&2; exit 1; }
    if [ -n "$sign_id" ]; then
      identity=$(security find-identity -v -p codesigning | grep -F "\"$sign_id\"")
      [ -n "$identity" ] || identity=$(security find-identity -v -p codesigning | grep -F " $sign_id ")
      [ -n "$identity" ] || { echo "package: OGIVE_SIGN_ID is not a valid signing identity in the keychain (security find-identity -v -p codesigning)" >&2; exit 1; }
      # After a renewal two valid certificates can share a name, and codesign would refuse it as
      # ambiguous only after the build
      [ "$(print -r -- "$identity" | grep -c .)" = 1 ] \
        || { echo "package: more than one certificate is named OGIVE_SIGN_ID; use the SHA-1 hash from security find-identity -v -p codesigning as OGIVE_SIGN_ID" >&2; exit 1; }
      print -r -- "$identity" | grep -q '"Developer ID Application: ' || { echo "package: OGIVE_SIGN_ID must be a Developer ID Application certificate" >&2; exit 1; }
      if [ -n "$notary" ]; then
        xcrun notarytool history --keychain-profile "$notary" >/dev/null 2>&1 \
          || { echo "package: notarytool cannot use the keychain profile \"$notary\" (xcrun notarytool store-credentials, docs/mac-signing.md)" >&2; exit 1; }
      else
        echo "package: warning: OGIVE_NOTARY_PROFILE is not set, so this Mac zip is signed with the Developer ID but not notarized; macOS still asks for Open Anyway" >&2
      fi
    fi
    ;;
esac
name="Ogive-$version-$rid"
stage="$out/$name"
# Both trees must be committed (no changed or untracked file under what the build reads), and both
# commits are taken now, before the build; the source zip is made from exactly those (source_zip.py refuses if either moved)
commits=$(python3 "$here/source_zip.py" commits "$root" "$GmpRoot") || { echo "package: commit Ogive's and GMP's changes first" >&2; exit 1; }
ogive_commit=${commits%% *}; gmp_commit=${commits##* }
[ -n "$ogive_commit" ] && [ -n "$gmp_commit" ] && [ "$ogive_commit" != "$gmp_commit" ] || { echo "package: cannot read the two commits" >&2; exit 1; }
# The shipped database is checked before the build: GMP's bundled-database holds exactly its four tables and
# the pictures (nothing else may ride along), and the zip is checked against this list below
shipped_db="${GmpRoot}bundled-database"
db_files=$(cd "$shipped_db" 2>/dev/null && find . -type f | sed 's|^\./||' | LC_ALL=C sort)
for t in caliber image projectile propellant; do
  print -r -- "$db_files" | grep -qxF "$t.xml" || { echo "package: no $t.xml in GMP's bundled-database ($shipped_db; GMP's tools/fetch-database.sh)" >&2; exit 1; }
done
print -r -- "$db_files" | grep -q -E '^pictures/[^/]+\.jpg$' || { echo "package: no pictures in GMP's bundled-database" >&2; exit 1; }
odd=$(print -r -- "$db_files" | grep -v -E '^((caliber|image|projectile|propellant)\.xml|pictures/[^/]+\.jpg)$')
[ -z "$odd" ] || { echo "package: GMP's bundled-database holds files that are not GMP's Database folder:" >&2; print -r -- "$odd" >&2; exit 1; }
rm -rf "$stage" "$out/$name.zip" || exit 1
mkdir -p "$stage" || exit 1
# OgiveSelfTestExamples=false, so the release carries none of GMP's validation loads (the self-test's
# development examples, src/Ogive/SelfTest/Examples.targets); the source zip's build agrees (its Directory.Build.props says false)
# The .NET runtime bundled into each zip: the newest 10.0 patch on NuGet, not the one the SDK knows (it lags behind).
# The same pin as GMP's packaging/grtmultiplatform/package.sh; raise it with each .NET 10 patch.
net_runtime="${NET_RUNTIME:-10.0.16}"
dotnet publish "$root/src/Ogive" -c Release -r "$rid" --self-contained -p:RuntimeFrameworkVersion="$net_runtime" "-p:GmpRoot=$GmpRoot" -p:OgiveSelfTestExamples=false -p:DebugType=none -p:DebugSymbols=false -o "$stage/Ogive" -v q --nologo || exit 1
# and the program is checked: no example load or its stored results in Ogive.dll's resources (their names are plain ASCII there)
LC_ALL=C grep -a -q -E 'Ogive\.SelfTest\.(Example [0-9]|engine-expected)' "$stage/Ogive/Ogive.dll" && { echo "package: Ogive.dll carries the self-test's example loads" >&2; exit 1; }
mkdir -p "$stage/Ogive/Loads" || exit 1
# OgiveSelfTest.exe: Ogive.exe as a console program, so the self-test can be run and waited for over ssh
case "$rid" in win-*) python3 "$here/console_exe.py" "$stage/Ogive" >/dev/null || exit 1 ;; esac
find "$stage" \( -name '*.db' -o -name '*.dbempty' -o -name '*.secret' -o -name '*.pdb' \) -delete
# the runtime's crash-dump and debugger pieces are not needed to run (the zip holds what Ogive uses and nothing else);
# Ogive writes its own crash report (Core/CrashLog)
find "$stage" \( -name 'createdump.exe' -o -name 'mscordbi.dll' -o -name 'mscordaccore*.dll' \) -delete
# And their Mac and Linux namesakes; and the LTTng tracing provider, which nothing loads unless tracing is on
find "$stage" \( -name 'createdump' -o -name 'libmscordbi.dylib' -o -name 'libmscordaccore.dylib' -o -name 'libmscordbi.so' -o -name 'libmscordaccore.so' \
  -o -name 'libcoreclrtraceptprovider.so' \) -delete
# GMP's Database folder beside the program (on a Mac it moves into Contents/MacOS with it, before signing)
cp -R "$shipped_db" "$stage/Ogive/Database" || { echo "package: cannot copy GMP's Database folder" >&2; exit 1; }
# the READ ME: English beside Ogive.exe, and one per language in "READ ME languages" (built from the app's own strings)
# Each system's own READ ME (how to start, what it runs on, its paths)
case "$rid" in osx-*) platform=mac ;; linux-*) platform=linux ;; *) platform=win ;; esac
# A notarized build leaves out the "not notarized yet" paragraph (Readme.Mac.Unsigned)
[ "$platform" = mac ] && [ -n "$notary" ] && platform=mac-notarized
python3 "$here/readme.py" "$root/src/Ogive/Lang" "$version" "$stage/Ogive" "$platform" || exit 1
# Ogive is GPL-3.0-only. The licence text, the notices of every NuGet package this build ships (made
# from its own deps.json; notices.py refuses a package or licence it does not know) and GMP's notice, beside Ogive.exe
cp "$root/LICENSE.txt" "$stage/Ogive/LICENSE.txt" || { echo "package: no LICENSE.txt" >&2; exit 1; }
cp "$here/GMP-NOTICE.txt" "$stage/Ogive/GMP-NOTICE.txt" || { echo "package: no GMP-NOTICE.txt" >&2; exit 1; }
python3 "$here/notices.py" "$stage/Ogive/THIRD-PARTY-NOTICES.txt" "$stage/Ogive/Ogive.deps.json" || { echo "package: the notices could not be made" >&2; exit 1; }
# The Mac's Ogive.app holds the program (Contents/MacOS), its Info.plist and icon; the READ MEs, licences,
# Loads and OgiveSelfTest stay beside it, where Ogive looks for them (Database.DataDir). Linux gets its self-test
# script, install.sh (menu entry, icon, load file type; per user, no sudo) and the icon.
case "$rid" in
  osx-*)
    bundle="$stage/Ogive/Ogive.app/Contents"
    mkdir -p "$stage/MacOS" || exit 1
    for f in "$stage/Ogive"/*(ND); do
      case "${f:t}" in Loads|"READ ME.txt"|"READ ME languages"|LICENSE.txt|THIRD-PARTY-NOTICES.txt|GMP-NOTICE.txt) ;; *) mv "$f" "$stage/MacOS/" || exit 1 ;; esac
    done
    mkdir -p "$bundle/Resources" && mv "$stage/MacOS" "$bundle/MacOS" || exit 1
    sed "s/@VERSION@/$version/g" "$here/mac/Info.plist" >"$bundle/Info.plist" && plutil -lint -s "$bundle/Info.plist" || exit 1
    cp "$here/Ogive.icns" "$bundle/Resources/Ogive.icns" || exit 1
    cp "$here/mac/OgiveSelfTest" "$stage/Ogive/OgiveSelfTest" && chmod 755 "$stage/Ogive/OgiveSelfTest" "$bundle/MacOS/Ogive" || exit 1
    # beside Ogive.app: dragged onto Terminal, it clears the download block from this Ogive folder only (READ ME.txt)
    cp "$here/mac/Unblock Ogive.command" "$stage/Ogive/Unblock Ogive.command" && chmod 755 "$stage/Ogive/Unblock Ogive.command" || exit 1
    if [ -n "$sign_id" ] || [ "$sign_test" = 1 ]; then
      # Inside out, never --deep: each file in Contents/MacOS but the apphost (the dylibs are Mach-O; codesign
      # keeps the .dll and .json files' signatures in extended attributes, as --deep did), then the bundle, which signs
      # the apphost with the entitlements. The hardened runtime (--options runtime) and a secure timestamp are what
      # notarization asks for; the ad hoc dry run (OGIVE_SIGN_TEST=1) has no timestamp, as Apple stamps only a real identity.
      id="${sign_id:--}"; stamp=--timestamp; entitlements="$here/mac/Ogive.entitlements"
      if [ "$id" = - ]; then
        # the dry run only: an ad hoc signature has no Team ID, so library validation would refuse Ogive's own dylibs
        # ("different Team IDs"); the dry run turns it off. A Developer ID signs them all with one Team ID, so a real
        # build keeps library validation on and ships mac/Ogive.entitlements unchanged.
        stamp=--timestamp=none; entitlements="$stage/dry-run.entitlements"
        cp "$here/mac/Ogive.entitlements" "$entitlements" && /usr/libexec/PlistBuddy -c "Add :com.apple.security.cs.disable-library-validation bool true" "$entitlements" >/dev/null || exit 1
      fi
      for f in "$bundle/MacOS"/**/*(.ND); do
        [ "$f" = "$bundle/MacOS/Ogive" ] && continue
        signed=$(codesign --force --options runtime $stamp --sign "$id" "$f" 2>&1) || { printf '%s\n' "$signed" >&2; echo "package: codesign failed on ${f:t}" >&2; exit 1; }
      done
      signed=$(codesign --force --options runtime $stamp --entitlements "$entitlements" --sign "$id" "$stage/Ogive/Ogive.app" 2>&1) \
        || { printf '%s\n' "$signed" >&2; echo "package: codesign failed on Ogive.app" >&2; exit 1; }
      codesign --verify --deep --strict "$stage/Ogive/Ogive.app" || { echo "package: the signature does not verify" >&2; exit 1; }
      codesign -d --verbose=1 "$stage/Ogive/Ogive.app" 2>&1 | grep -q '^CodeDirectory .*flags=.*(.*runtime' || { echo "package: Ogive.app is not signed with the hardened runtime" >&2; exit 1; }
      # And the entitlements went in (without allow-jit CoreCLR does not start)
      granted=$(codesign -d --entitlements - --xml "$stage/Ogive/Ogive.app" 2>/dev/null)
      for e in allow-jit allow-unsigned-executable-memory; do
        print -r -- "$granted" | grep -q "com.apple.security.cs.$e" || { echo "package: Ogive.app is signed without the $e entitlement" >&2; exit 1; }
      done
    else
      # codesign's own words are kept, and shown when it fails ("replacing existing signature" otherwise)
      signed=$(codesign --force --deep --sign - "$stage/Ogive/Ogive.app" 2>&1) || { printf '%s\n' "$signed" >&2; echo "package: codesign failed" >&2; exit 1; }
      codesign --verify --deep --strict "$stage/Ogive/Ogive.app" || { echo "package: the signature does not verify" >&2; exit 1; }
    fi
    ;;
  linux-*)
    cp "$here/linux/OgiveSelfTest" "$here/linux/install.sh" "$stage/Ogive/" && cp "$root/src/Ogive/Assets/Ogive.png" "$stage/Ogive/Ogive.png" || exit 1
    chmod 755 "$stage/Ogive/OgiveSelfTest" "$stage/Ogive/install.sh" "$stage/Ogive/Ogive" || exit 1
    ;;
esac
case "$rid" in
  # the signature of each file in Contents/MacOS that is not Mach-O (the .dll and .json files) lives in extended
  # attributes; ditto keeps them as Finder does (__MACOSX/…/._name), and Finder's unzip or ditto puts them back.
  # A plain unzip leaves them in __MACOSX, and that copy's signature does not verify.
  osx-*) ditto -c -k --sequesterRsrc --noqtn --keepParent "$stage/Ogive" "$out/$name.zip" || exit 1 ;;
  *) (cd "$stage" && zip -qry "../$name.zip" Ogive) || exit 1 ;;
esac
# The Mac app as Finder unzips it must still verify (it did not when the attributes were left out)
case "$rid" in
  osx-*)
    check=$(mktemp -d) || exit 1
    ditto -x -k "$out/$name.zip" "$check" && codesign --verify --deep --strict "$check/Ogive/Ogive.app" \
      || { echo "package: the unzipped Ogive.app's signature does not verify" >&2; rm -rf "$check"; exit 1; }
    rm -rf "$check"
    ;;
esac
# what the zip must hold, and what it must not: never a user's side file (every kind;
# SelfTestTests checks every side file's name is in this list), nor a move-in copy (a
# "Moved in" folder, a user folder, its tables, BNP1 powders or session), nor a profile, nor the store's
# set-aside copies ({file}.outside-, .damaged- and .too-big-<date>), nor a portable marker or its data
# folder (Ogive.portable, OgiveData). Nor a move file (.ogivemove), a file Setup set
# aside or was writing (.ogive-old, .ogive-new), Setup's install-list.json, a self-test report or its marker, a load
# handed to the system (.gmpload as well as .grtload), a profile key file, a print's or a browser's temp folder, a
# ticket, a key or a recent list. setup.sh reads this very line (the bad= line below), so both refuse the same names.
# A function, run on the zip before it is sent to Apple's notary service (nothing on the list may
# leave this machine) and again on the stapled zip; a zip that fails it is removed.
check_zip() {
list=$(unzip -Z1 "$out/$name.zip") || { rm -f "$out/$name.zip"; exit 1; }
# Each system's program files, then what every build holds
case "$rid" in
  osx-*) needs=(Ogive/Ogive.app/Contents/Info.plist Ogive/Ogive.app/Contents/MacOS/Ogive Ogive/Ogive.app/Contents/MacOS/Ogive.dll
      Ogive/Ogive.app/Contents/MacOS/Ogive.runtimeconfig.json Ogive/Ogive.app/Contents/Resources/Ogive.icns
      Ogive/Ogive.app/Contents/_CodeSignature/CodeResources Ogive/OgiveSelfTest "Ogive/Unblock Ogive.command") ;;
  linux-*) needs=(Ogive/Ogive Ogive/Ogive.dll Ogive/Ogive.runtimeconfig.json Ogive/OgiveSelfTest Ogive/install.sh Ogive/Ogive.png) ;;
  *) needs=(Ogive/Ogive.exe Ogive/Ogive.dll Ogive/OgiveSelfTest.exe Ogive/Ogive.runtimeconfig.json) ;;
esac
# the Mac's scripts beside Ogive.app must keep their run bit in the zip (Finder's unzip and ditto put it back)
case "$rid" in
  osx-*)
    for script in Ogive/OgiveSelfTest "Ogive/Unblock Ogive.command"; do
      unzip -Z "$out/$name.zip" "$script" 2>/dev/null | grep -q '^-rwx' || { echo "package: $script is not executable in the zip" >&2; rm -f "$out/$name.zip"; exit 1; }
    done
    ;;
esac
# GMP's Database folder, exactly: its files and no others, where this system's program looks for it
case "$rid" in osx-*) db_in=Ogive/Ogive.app/Contents/MacOS/Database/ ;; *) db_in=Ogive/Database/ ;; esac
db_want=$(print -r -- "$db_files" | sed "s|^|$db_in|")
db_have=$(print -r -- "$list" | grep -v '^__MACOSX/' | grep -i -E '(^|/)Database/' | grep -v '/$' | LC_ALL=C sort)
[ "$db_have" = "$db_want" ] || { echo "package: the zip's Database folder is not GMP's bundled-database" >&2; rm -f "$out/$name.zip"; exit 1; }
for need in "${needs[@]}" "Ogive/READ ME.txt" "Ogive/READ ME languages/READ ME de.txt" Ogive/Loads/ \
    Ogive/LICENSE.txt Ogive/THIRD-PARTY-NOTICES.txt Ogive/GMP-NOTICE.txt; do
  print -r -- "$list" | grep -qxF "$need" || { echo "package: $need is missing from the zip" >&2; rm -f "$out/$name.zip"; exit 1; }
done
# The native libraries a Mac or Linux build runs on (and the Mac's icon) are let through, only where that
# build keeps them; the list below still refuses them anywhere else
case "$rid" in
# And GMP's Database folder (its four tables and pictures/*.jpg), only there; the source zip refuses it all
  osx-*) allowed='^(Ogive/Ogive\.app/Contents/(MacOS/([^/]+\.dylib|Database/((caliber|image|projectile|propellant)\.xml|pictures/([^/]+\.jpg)?)?)|Resources/Ogive\.icns)|__MACOSX/(Ogive/(Ogive\.app/(Contents/(MacOS/(\._[^/]+\.(dll|json)|Database/(\._(caliber|image|projectile|propellant)\.xml|pictures/(\._[^/]+\.jpg)?)?)?)?)?)?)?)$' ;;
  linux-*) allowed='^Ogive/([^/]+\.so|Database/((caliber|image|projectile|propellant)\.xml|pictures/([^/]+\.jpg)?)?)$' ;;
  *) allowed='^Ogive/Database/((caliber|image|projectile|propellant)\.xml|pictures/([^/]+\.jpg)?)?$' ;;
esac
list=$(print -r -- "$list" | grep -v -E "$allowed")
bad=$(print -r -- "$list" | grep -i -E '\.(pdb|db|dbempty|secret|icns|dylib|so|app|cs|csproj|sln|user)$|(^|/)(tests?|bin|obj)/|\.Tests?\.|\.DS_Store|^__MACOSX|crash-.*\.txt|prefs\.json|(^|/)profiles(\.json(\.bak)?$|/)|\.grtload$|(^|/)(ammo-labels|batch-recipes|brass-cases|brass-lots|bullets|cast|checklists|db-changes|downrange|equipment|explorer|find|group-stats|handguns|load-history|lots|manual-loads|matches|optics|pressure-traces|range-days|range-hands|range-plans|range-waits|rifles|spreads|stock|string-conditions|string-days|suppressors|typo-checks|weather-logs|workups|your-data)\.json(\.bak)?$|(^|/)(range-journal|drafts)/|\.outside-[0-9]|\.(damaged|too-big)-[0-9]|(^|/)Moved in |(^|/)UserData/|(^|/)(bnp1-powders[^/]*|session)\.json$|(^|/)(caliber|projectile|propellant|gun)\.xml$|(^|/)(bundled-)?Database/|(^|/)Ogive\.portable$|(^|/)OgiveData/|\.ogivemove$|\.ogive-(old|new)$|(^|/)install-list\.json$|(^|/)(Ogive-selftest-report|report)\.txt$|(^|/)\.ogive-selftest|\.gmpload$|\.profile(-key|-ticket)?$|(^|/)Ogive-(print|browser)-|(^|/)(key\.bin|ticket|recent\.json)$')
[ -z "$bad" ] || { echo "package: the zip holds files it should not:" >&2; print -r -- "$bad" >&2; rm -f "$out/$name.zip"; exit 1; }
}
check_zip
# Notarization (OGIVE_NOTARY_PROFILE). The zip goes to Apple's notary service and is waited for; Accepted, the
# ticket is stapled to Ogive.app (so Gatekeeper accepts it offline), the zip is made again and its unzipped copy must
# verify and pass Gatekeeper (spctl) as notarized. Anything else stops the build, removes the zip and prints the
# submission id with the command that shows Apple's log. It runs after check_zip, so only a zip that passed the
# must-not list is uploaded; the zip made again after stapling is checked again.
case "$rid" in
  osx-*)
    if [ -n "$notary" ]; then
      echo "package: sending $name.zip to Apple's notary service and waiting (a few minutes)" >&2
      result=$(xcrun notarytool submit "$out/$name.zip" --keychain-profile "$notary" --wait --timeout 2h --output-format json 2>&1)
      sub_id=$(print -r -- "$result" | python3 -c 'import json,sys
for l in reversed(sys.stdin.read().splitlines()):
    try: d = json.loads(l)
    except ValueError: continue
    if isinstance(d, dict) and d.get("id"): print(d["id"], d.get("status", "")); break')
      sub_status=${sub_id#* }; sub_id=${sub_id%% *}
      if [ "$sub_status" != Accepted ]; then
        rm -f "$out/$name.zip"
        if [ -n "$sub_id" ]; then
          echo "package: notarization of $name.zip ended ${sub_status:-without a status} (submission id $sub_id); Apple's log: xcrun notarytool log $sub_id --keychain-profile \"$notary\"" >&2
        else
          printf '%s\n' "$result" >&2
          echo "package: notarytool could not submit $name.zip (no submission id); try: xcrun notarytool history --keychain-profile \"$notary\"" >&2
        fi
        exit 1
      fi
      echo "package: notarized (submission id $sub_id)" >&2
      # Right after Accepted the ticket may not be on Apple's servers yet ("Record not found"), so
      # stapling is tried five times, 30 seconds apart, before a good notarization is given up
      stapled=0
      for n in 1 2 3 4 5; do
        xcrun stapler staple -q "$stage/Ogive/Ogive.app" && { stapled=1; break; }
        [ "$n" = 5 ] || { echo "package: the ticket is not ready yet; stapling again in 30 seconds" >&2; sleep 30; }
      done
      [ "$stapled" = 1 ] && xcrun stapler validate -q "$stage/Ogive/Ogive.app" \
        || { rm -f "$out/$name.zip"; echo "package: stapling the ticket to Ogive.app failed (submission id $sub_id)" >&2; exit 1; }
      rm -f "$out/$name.zip" && ditto -c -k --sequesterRsrc --noqtn --keepParent "$stage/Ogive" "$out/$name.zip" || exit 1
      check=$(mktemp -d) || exit 1
      ditto -x -k "$out/$name.zip" "$check" && codesign --verify --deep --strict "$check/Ogive/Ogive.app" \
        && gatekeeper=$(spctl -a -vv -t exec "$check/Ogive/Ogive.app" 2>&1) && print -r -- "$gatekeeper" | grep -q 'source=Notarized Developer ID' \
        || { printf '%s\n' "$gatekeeper" >&2; echo "package: the stapled, unzipped Ogive.app does not pass Gatekeeper (submission id $sub_id)" >&2; rm -rf "$check"; rm -f "$out/$name.zip"; exit 1; }
      rm -rf "$check"
      # Gatekeeper's verdict and source only, not the origin line with the developer's name and Team ID
      print -r -- "$gatekeeper" | grep -E ': accepted$|^source=' >&2
      check_zip
    fi
    ;;
esac
rm -rf "$stage"
# The source zip beside it, from the same commit (git archive of HEAD, plus GMP's HEAD for gmp-src/, an allowlist of paths, a guard that
# reads the finished zip; source_zip.py). The release is not finished without it: the script stops here if it is missing.
# It uses the must-not list above (the same sed as setup.sh), minus the endings a source zip is made of.
if [ "${OGIVE_SOURCE:-1}" = 0 ]; then echo "$out/$name.zip"; exit 0; fi
srczip="$out/Ogive-$version-source.zip"
rm -f "$srczip" || exit 1
must_not=$(sed -n "s/^bad=.*grep -i -E '\\(.*\\)')\$/\\1/p" "$here/package.sh")
[ -n "$must_not" ] || { echo "package: cannot read the must-not list for the source zip" >&2; exit 1; }
python3 "$here/source_zip.py" make "$root" "$version" "$srczip" "$must_not" "$GmpRoot" "$ogive_commit" "$gmp_commit" || { echo "package: the source zip could not be made" >&2; exit 1; }
srclist=$(unzip -Z1 "$srczip") || exit 1
for need in BUILDING.txt LICENSE.txt src/Ogive/Ogive.csproj Ogive.sln global.json packaging/package.sh; do
  print -r -- "$srclist" | grep -qxF "$need" || { echo "package: $need is missing from the source zip" >&2; exit 1; }
done
[ -s "$srczip" ] && [ -s "$out/$name.zip" ] || { echo "package: a release zip is missing" >&2; exit 1; }
echo "$out/$name.zip"
echo "$srczip"
