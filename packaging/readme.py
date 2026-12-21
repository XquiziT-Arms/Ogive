#!/usr/bin/env python3
"""Writes the READ ME files of a zip, one per language, from the app's own language files.

  readme.py <Lang folder> <version> <out folder> [win|mac|mac-notarized|linux]

Each system gets its own (win, the default, is the Windows zip's, as before). The Mac and Linux ones have
their own start, platform, warning and open paragraphs (Readme.Mac.*, Readme.Linux.*); the database, portable and
self-test paragraphs are the Windows ones with the program's and GMP's names and paths made that system's (UNIX
below), each of which must be in every language's text exactly once, or nothing is written. mac-notarized is
the Mac one with Readme.Mac.Quarantine (the xattr hint alone) in place of Readme.Mac.Unsigned ("not notarized by Apple
yet"), for a build package.sh has notarized: a notarized Ogive.app unzipped from a download is still run from a hidden
copy (App Translocation) until it is moved, so the hint stays.

Out folder gets `READ ME.txt` (English) and, in `READ ME languages/`, `READ ME <code>.txt` for every language
(27 with English). The safety sentence is About.ASimulationIsNotLoad, the very string the app shows, never a
copy. Files are UTF-8 with a BOM and CRLF line ends, so Notepad shows every script correctly. Lines are wrapped
at about 100 columns (Notepad does not wrap by default); a numbered item's later lines hang under its text."""
import glob, json, os, re, sys, unicodedata

WIDTH = 100
# never at the start of a line / never at the end of one (Japanese and Chinese break between any two characters)
NO_START = set("、。，．・：；！？）」』】〉》〕”’ー々…,.;:!?)")
NO_END = set("（「『【〈《〔“‘(")

def cols(s):
    """Columns in Notepad: wide (CJK) characters take two."""
    return sum(2 if unicodedata.east_asian_width(c) in "WF" else 1 for c in s)

def units(s):
    """The pieces a line may break between, each with the spaces before it: words, and single wide characters."""
    out, i = [], 0
    while i < len(s):
        j = i
        while j < len(s) and s[j] == " ": j += 1
        space, i = s[i:j], j
        if i >= len(s): break
        j = i + 1
        if cols(s[i]) == 1:
            while j < len(s) and s[j] != " " and cols(s[j]) == 1: j += 1
        while j < len(s) and s[j] in NO_START: j += 1
        piece = s[i:j]
        if out and not space and (out[-1][1][-1] in NO_END): out[-1] = (out[-1][0], out[-1][1] + piece)
        else: out.append((space, piece))
        i = j
    return out

def wrap(s):
    numbered = re.match(r"\d+\.\s", s)
    hang = " " * len(numbered.group()) if numbered else ""
    lines, line = [], ""
    for space, piece in units(s):
        if line.strip() and cols(line) + cols(space) + cols(piece) > WIDTH:
            lines.append(line.rstrip())
            line = hang + piece
        else:
            line += (space if line else "") + piece
    if line: lines.append(line.rstrip())
    return lines or [""]

# The Windows names and paths in the shared paragraphs, and what they are on a Mac and on Linux
UNIX = {
    "mac": {
        "Readme.Db1": [("Ogive.exe", "Ogive.app")],
        "Readme.Db2": [("%APPDATA%\\GRTMultiPlatform", "~/Library/Application Support/GRTMultiPlatform")],
        "Readme.Db3": [("Ogive.exe", "Ogive.app/Contents/MacOS/Ogive")],   # The shipped Database folder, inside the bundle
        "Readme.Db4": [("UserData\\Database", "UserData/Database"), ("GRTMultiPlatform.exe", "GRTMultiPlatform.app")],
        "Readme.DbNone": [("Ogive.exe", "Ogive.app")],
        "Readme.Portable": [("Ogive.exe", "Ogive.app")],
        "SelfTest.Readme": [("OgiveSelfTest.exe report.txt", "./OgiveSelfTest report.txt"),
                            ("Ogive.exe --selftest report.txt", "Ogive.app/Contents/MacOS/Ogive --selftest report.txt")],
        "Release.Licence": [("Ogive.exe", "Ogive.app")],
    },
    "linux": {
        "Readme.Db1": [("Ogive.exe", "Ogive")],
        "Readme.Db2": [("%APPDATA%\\GRTMultiPlatform", "~/.config/GRTMultiPlatform")],
        "Readme.Db3": [("Ogive.exe", "Ogive")],
        "Readme.Db4": [("UserData\\Database", "UserData/Database"), ("GRTMultiPlatform.exe", "GRTMultiPlatform")],
        "Readme.DbNone": [("Ogive.exe", "Ogive")],
        "Readme.Portable": [("Ogive.exe", "Ogive")],
        "SelfTest.Readme": [("OgiveSelfTest.exe report.txt", "./OgiveSelfTest report.txt"),
                            ("Ogive.exe --selftest report.txt", "./Ogive --selftest report.txt")],
        "Release.Licence": [("Ogive.exe", "Ogive")],
    },
}

def text(lang, version, platform="win"):
    notarized = platform == "mac-notarized"
    if notarized: platform = "mac"
    def t(k):
        s = lang[k]
        for old, new in UNIX.get(platform, {}).get(k, []):
            if s.count(old) != 1: raise ValueError(f"{k} does not hold {old} once")
            s = s.replace(old, new)
        return s
    if platform != "win":
        own = "Readme.Mac." if platform == "mac" else "Readme.Linux."
        warning = [t(own + ("Quarantine" if notarized else "Unsigned")), ""] if platform == "mac" else []
        # A plain unzip drops the signature's extended attributes; Finder or ditto keep them
        unzip = [t(own + "Unzip"), ""] if platform == "mac" else []
        paras = [t("Readme.Title").format(version), "", t(own + "Start"), "", *unzip, t(own + "Platforms"), "", *warning,
                 t(own + "Open"), "",
                 t("Readme.DbIntro"), t("Readme.Db1"), t("Readme.Db2"), t("Readme.Db3"), t("Readme.Db4"), t("Readme.DbNone"), "",
                 t("Readme.Portable"), "", t("SelfTest.Readme"), "", t("Release.Licence"), t("Release.Source0").format(version), "",
                 t("About.ASimulationIsNotLoad"), ""]
        return "\r\n".join(l for p in paras for l in wrap(p))
    # How to install (Setup or the zip), what it runs on, the unsigned-file warning, the
    # portable copy and the licence; Readme.Start ("Nothing to install") is no longer used
    paras = [t("Readme.Title").format(version), "", t("Readme.StartInstalled"), "", t("Readme.Platforms"), "",
             t("Readme.Unsigned"), "", t("Readme.Open"), "",
             t("Readme.DbIntro"), t("Readme.Db1"), t("Readme.Db2"), t("Readme.Db3"), t("Readme.Db4"), t("Readme.DbNone"), "",
             t("Readme.Portable"), "", t("SelfTest.Readme"), "", t("Release.Licence"), t("Release.Source0").format(version), "",
             t("About.ASimulationIsNotLoad"), ""]
    return "\r\n".join(l for p in paras for l in wrap(p))

def write(path, body):
    with open(path, "w", encoding="utf-8-sig", newline="") as f: f.write(body)

def main(a):
    if len(a) not in (3, 4) or (len(a) == 4 and a[3] not in ("win", "mac", "mac-notarized", "linux")): print(__doc__); return 1
    folder, version, out = a[:3]
    platform = a[3] if len(a) == 4 else "win"
    os.makedirs(os.path.join(out, "READ ME languages"), exist_ok=True)
    for p in sorted(glob.glob(os.path.join(folder, "*.json"))):
        code = os.path.basename(p)[:-5]
        with open(p, encoding="utf-8") as f: lang = json.load(f)
        try: body = text(lang, version, platform)
        except KeyError as e:
            print(f"readme.py: {p} has no {e.args[0]}", file=sys.stderr)
            return 1
        except ValueError as e:
            print(f"readme.py: {p}: {e}", file=sys.stderr)
            return 1
        write(os.path.join(out, "READ ME languages", f"READ ME {code}.txt"), body)
        if code == "en": write(os.path.join(out, "READ ME.txt"), body)
    return 0

sys.exit(main(sys.argv[1:]))
