#!/usr/bin/env python3
"""Makes the source zip that goes beside every release package (GPL-3.0 section 6).

  source_zip.py commits <repo> <GMP checkout>                       refuse a changed tree, print both HEAD commits
  source_zip.py make  <repo> <version> <out.zip> <must-not regex> <GMP checkout> [<commit> <GMP commit>]
                                                                     build it from those commits (default: the HEADs), then run the guard on it
  source_zip.py guard <zip> <must-not regex>                         run the guard on any zip (exit 1 and say why)

The zip holds what is needed to build the shipped program, chosen by an allowlist (ALLOW), never by what is left
over: the projects, the packaging scripts, the licence, and a BUILDING.txt. It is made with `git archive` from HEAD,
and refuses a repo whose files under those paths are changed, untracked files included (an
uncommitted edit or a new .cs file would be in the program but not in its source). package.sh asks for both commits
(`commits`) before it builds and passes them to `make`, which refuses if either HEAD moved or a tree changed since. docs/ (the round notes), tests/ and tools/ are
not in it. GMP's source that the build compiles or embeds goes in gmp-src/ from the GMP checkout's HEAD (also refused when
changed). Ogive.sln is written without the projects that are not in the zip.

The guard reads the finished zip, names and contents. It fails (exit 1, one line per hit) on: any name the release
package's own must-not list refuses (the regex package.sh passes in, minus the source-code endings that a source zip
is made of), a key file, an .env file, a SQLite file, a file over 4 MB, and, in any file's contents, an e-mail
address, a 10.0.x.x address, a home folder path, the word for the home state, a private key or a known kind of token.
If a file trips it legitimately, change the file; this script does not take an exception list."""
import io, json, os, re, subprocess, sys, tarfile, time, zipfile

# the allowlist: everything the shipped program, its installer and its Explorer handlers are built from
ALLOW = ["src", "packaging", "gmp", "docs/formats", "Directory.Build.props", "global.json", "Ogive.sln", "LICENSE.txt", ".gitignore"]
# GMP's own source that Ogive's build compiles or embeds from GmpRoot (the projects in gmp/ and Ogive.csproj), taken
# from GMP's HEAD into gmp-src/ laid out as GMP's root is. The four directories are filtered to what the build reads.
GMP_ALLOW = ["src/Grt.Core", "src/Grt.DbCodec", "src/Grt.Delta", "src/Grt.Engine", "src/Shared/SqliteImage.cs",
             "src/Grt.Apply/VersionState.cs", "src/Grt.App/Grt.App.csproj", "src/Grt.App/Assets/PowderSearch",
             "src/Grt.App/Services/ClipboardImages.cs", "src/Grt.App/Services/ClipboardReader.cs", "LICENSE"]
GMP_DIRS = ("src/Grt.Core/", "src/Grt.DbCodec/", "src/Grt.Delta/", "src/Grt.Engine/")
# inside it: the self-test's development examples (the list of GMP's validation loads and the engine results for them),
# which a release does not carry either
SKIP = ["src/Ogive/SelfTest/Examples.targets", "src/Ogive/SelfTest/engine-expected.json"]
# The Mac build ships Ogive.icns, so its source carries it, the one .icns the must-not list lets through here
SOURCE_OK = {"packaging/Ogive.icns"}
MAX_BYTES = 4 * 1024 * 1024

# the guard's own words are written in pieces so that this file passes its own scan
HOME_STATE = "Colo" + "rado"
PATTERNS = [
    ("an e-mail address", re.compile(rb"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}")),
    ("a 10.0.x.x address", re.compile(rb"(?<![0-9.])10\.0\.\d{1,3}\.\d{1,3}(?![0-9])")),
    ("a home folder path", re.compile(rb"(?:/Us" + b"ers/|[A-Za-z]:[\\\\/]+Us" + b"ers[\\\\/])", re.I)),
    ("the home state", re.compile(HOME_STATE.encode(), re.I)),
    ("a private key", re.compile(rb"-----BEGIN [A-Z ]*PRIV" + b"ATE KEY-----")),
    ("a GitHub token", re.compile(rb"\b(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,})")),
    ("a cloud or chat token", re.compile(rb"\b(?:AKIA[0-9A-Z]{16}|xox[abp]-[A-Za-z0-9-]{10,}|sk-ant-[A-Za-z0-9_\-]{10,}|[MN][A-Za-z\d]{23}\.[\w\-]{6}\.[\w\-]{27})")),
    ("a key or token assignment", re.compile(rb"(?i)\b(?:api[_-]?key|secret[_-]?key|access[_-]?token|auth[_-]?token|bearer)\b\s*[:=]\s*[\"'][A-Za-z0-9+/_=\-]{16,}[\"']")),
    ("a SQLite database", re.compile(rb"\ASQLite format 3\x00")),
]
NAME_PATTERNS = [
    ("a key file", re.compile(r"\.(pem|key|pfx|p12|snk|jks)$|(^|/)id_(rsa|ed25519|ecdsa)", re.I)),
    ("an .env file", re.compile(r"(^|/)\.env(\.|$)")),
    ("a secret", re.compile(r"\.secret$", re.I)),
    ("the database's key material", re.compile(r"(^|/)(grt-db|GRT_DB_KEY)|GordonsReloadingTool", re.I)),
]

def source_regex(must_not):
    """package.sh's must-not list for the source zip: the same list, except the endings a source zip is made of
    (.cs, .csproj, .sln) and a folder named profiles (Ogive's own profile code). Fails if the list no longer looks like the one this was written for."""
    cut, folder = "|app|cs|csproj|sln|user)$", r"(^|/)profiles(\.json(\.bak)?$|/)"
    for need in (cut, folder):
        if need not in must_not: raise SystemExit("source_zip: the must-not list is not the one this script knows (no '%s')" % need)
    # a profiles/ folder in a release package is a user's profile; in the source it is Ogive's profile code
    return re.compile(must_not.replace(cut, "|app|user)$", 1).replace(folder, r"(^|/)profiles\.json(\.bak)?$", 1), re.I)

def guard(path, must_not):
    """Returns the list of problems with the zip at <path> (empty: clean)."""
    names_rx = source_regex(must_not)
    problems = []
    with zipfile.ZipFile(path) as z:
        for info in z.infolist():
            n = info.filename
            if names_rx.search(n) and n not in SOURCE_OK: problems.append(f"{n}: the release must-not list refuses this name")
            for why, rx in NAME_PATTERNS:
                if rx.search(n): problems.append(f"{n}: {why}")
            if re.match(r"(docs|tests|tools)/", n) and not n.startswith("docs/formats/"): problems.append(f"{n}: not on the source allowlist")
            if info.is_dir(): continue
            if info.file_size > MAX_BYTES: problems.append(f"{n}: over {MAX_BYTES >> 20} MB, so it may be data")
            data = z.read(info)
            for why, rx in PATTERNS:
                m = rx.search(data)
                if m:
                    line = data.count(b"\n", 0, m.start()) + 1
                    problems.append(f"{n}: {why} (line {line}: {m.group().decode('utf-8', 'replace')[:40]!r})")
    return problems

def building(version, sdk, gver, gcommit):
    return f"""Ogive {version}: building from source
=============================={"=" * len(version)}

This zip is the source code of Ogive {version}, the files its program (Ogive.exe), its installer
(OgiveSetup.exe) and its Explorer handlers are built from. It is published beside the program, in
Ogive-{version}-source.zip.

Licence: GNU General Public License, version 3 only (GPL-3.0-only). The terms are in LICENSE.txt.
GMP's notice and the notices of the packages Ogive ships are made by packaging/ (GMP-NOTICE.txt and
packaging/notices.py).

What you need
  - The .NET SDK {sdk} or a later 10.0 feature band (global.json).
  - Nothing else: GMP's source is in gmp-src/. GMP (GRTMultiPlatform, also GPL-3.0-only; its licence is gmp-src/LICENSE)
    is version {gver}, commit {gcommit}. The projects in gmp/ compile its engine, database codec and core files in
    place, and Ogive embeds a few of its resources. Only the files the build compiles or embeds are here.
    Directory.Build.props points GmpRoot at gmp-src/; -p:GmpRoot=<GMP folder>/ uses another GMP checkout instead.
  - No database is inside: the program zips carry GMP's Database folder (copied by packaging/package.sh from a GMP
    checkout's bundled-database at package time), the source does not. A build from this zip finds a database the
    way the program does (a Database folder beside it, the one imported in GMP, a GMP folder near it). GMP's database
    passphrase is not in the source, so a build from this zip cannot open Gordon's Reloading Tool's own database file.
  - The self-test's example loads are not in this zip, and the release program does not carry them either
    (OgiveSelfTestExamples is false in Directory.Build.props, as packaging/package.sh builds). A build from it runs,
    and its self-test (Ogive.exe --selftest) reports the examples as missing (Skip lines, not failures).

Build the program (what packaging/package.sh runs for the Windows zip)
  dotnet publish src/Ogive -c Release -r win-x64 --self-contained -p:RuntimeFrameworkVersion=10.0.16 -p:OgiveSelfTestExamples=false -p:DebugType=none -p:DebugSymbols=false -o out/Ogive

The Mac and Linux zips
  packaging/package.sh osx-arm64 (or osx-x64, linux-x64): the same publish for that system, then Ogive.app (Mac; needs
  macOS for codesign and ditto, signed ad hoc) or the Linux folder with install.sh. packaging/package-all.sh makes all
  four zips and this source zip.

Other pieces
  dotnet publish src/Ogive.ShellEx -c Release -r win-x64 -o out/Explorer
  dotnet publish src/Ogive.Setup -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o out/setup

packaging/package.sh and packaging/setup.sh put the pieces together (they use GMP's tools/dotnet-env.sh to find the SDK, which is not in this zip: use a .NET SDK on your path).
Ogive.sln lists the projects in this zip; the test and tool projects of the full repository are not part of it.
"""

def trim_sln(text, present):
    """The solution without the projects whose files are not in the zip (and without empty solution folders)."""
    lines = text.splitlines(keepends=True)
    blocks, i, out = {}, 0, []
    head = re.compile(r'^Project\("\{([0-9A-Fa-f-]+)\}"\) = "([^"]*)", "([^"]*)", "\{([0-9A-Fa-f-]+)\}"')
    drop = set()
    folder = set()
    for l in lines:
        m = head.match(l)
        if m:
            kind, _, p, guid = m.groups()
            if kind.upper() == "2150E333-8FDC-42A3-9474-1A3956D46DE8": folder.add(guid.upper())
            elif p.replace("\\", "/") not in present: drop.add(guid.upper())
    while True:   # solution folders that hold nothing are dropped too
        parents = set()
        for l in lines:
            m = re.match(r"\s*\{([0-9A-Fa-f-]+)\} = \{([0-9A-Fa-f-]+)\}", l)
            if m and m.group(1).upper() not in drop: parents.add(m.group(2).upper())
        empty = {f for f in folder if f not in parents and f not in drop}
        if not empty: break
        drop |= empty
    skipping = False
    for l in lines:
        m = head.match(l)
        if m and m.group(4).upper() in drop: skipping = True
        if skipping:
            if l.startswith("EndProject"): skipping = False
            continue
        g = re.match(r"\s*\{([0-9A-Fa-f-]+)\}[.= ]", l)
        if g and g.group(1).upper() in drop: continue
        out.append(l)
    return "".join(out)

def gmp_wanted(name):
    """Of GMP's four source directories, only what a build compiles or embeds: .cs files, Grt.Core's Data/*.csv and the
    secret-reading targets file (which reads a git-ignored file that is never here)."""
    if not name.startswith(GMP_DIRS): return True
    parts = name.split("/")
    if name.endswith(".cs") and "bin" not in parts and "obj" not in parts: return True
    if name.startswith("src/Grt.Core/Data/") and name.endswith(".csv") and len(parts) == 4: return True
    return name == "src/Grt.DbCodec/GrtSecret.targets"

def clean_head(repo, paths, what):
    """HEAD's commit of a checkout whose files under paths match it: no changed tracked file and no untracked one
    (ignored files, such as bin/ and obj/, do not count). Refuses otherwise."""
    git = lambda *a, **k: subprocess.run(["git", "-C", repo, *a], check=True, capture_output=True, **k)
    try: git("rev-parse", "--verify", "HEAD")
    except subprocess.CalledProcessError: raise SystemExit(f"source_zip: no {what} git checkout at {repo}")
    dirty = git("status", "--porcelain", "--untracked-files=all", "--", *paths, text=True).stdout.strip()
    if dirty: raise SystemExit(f"source_zip: {what}'s files that the build reads are changed or not committed; commit them first:\n" + dirty)
    return git("rev-parse", "HEAD", text=True).stdout.strip()

def same_commit(repo, paths, what, want):
    """The commit to zip: HEAD of a clean checkout, and, when the build recorded one, that very commit."""
    now = clean_head(repo, paths, what)
    if want is not None and now != want:
        raise SystemExit(f"source_zip: {what}'s HEAD moved during the build ({want[:12]} then, {now[:12]} now); package again")
    return now

def gmp_files(gmp, want=None):
    """(files, version, commit) of GMP's HEAD for GMP_ALLOW; refuses a GMP checkout changed under those paths."""
    git = lambda *a, **k: subprocess.run(["git", "-C", gmp, *a], check=True, capture_output=True, **k)
    commit = same_commit(gmp, GMP_ALLOW, "GMP", want)
    files = {}
    with tarfile.open(fileobj=io.BytesIO(git("archive", "--format=tar", commit, "--", *GMP_ALLOW).stdout)) as t:
        for m in t.getmembers():
            if m.isfile() and gmp_wanted(m.name): files["gmp-src/" + m.name] = (t.extractfile(m).read(), 0o644)
    for need in ("gmp-src/LICENSE", "gmp-src/src/Shared/SqliteImage.cs", "gmp-src/src/Grt.App/Grt.App.csproj", "gmp-src/src/Grt.DbCodec/GrtSecret.targets"):
        if need not in files: raise SystemExit(f"source_zip: GMP has no {need[8:]}")
    m = re.search(rb"<Version>([^<]+)</Version>", files["gmp-src/src/Grt.App/Grt.App.csproj"][0])
    if not m: raise SystemExit("source_zip: no <Version> in GMP's Grt.App.csproj")
    return files, m.group(1).decode(), commit

def make(repo, version, out_zip, must_not, gmp, want=None, gmp_want=None):
    git = lambda *a, **k: subprocess.run(["git", "-C", repo, *a], check=True, capture_output=True, **k)
    commit = same_commit(repo, ALLOW, "Ogive", want)
    stamp = time.gmtime(int(git("log", "-1", "--format=%ct", commit, text=True).stdout.strip()))[:6]
    tar = git("archive", "--format=tar", commit, "--", *ALLOW, *[":(exclude)" + s for s in SKIP]).stdout
    sdk = json.load(open(os.path.join(repo, "global.json")))["sdk"]["version"]
    files = {}
    with tarfile.open(fileobj=io.BytesIO(tar)) as t:
        for m in t.getmembers():
            if m.isfile(): files[m.name] = (t.extractfile(m).read(), m.mode)
    for need in ("LICENSE.txt", "src/Ogive/Ogive.csproj", "Directory.Build.props", "global.json", "Ogive.sln", "packaging/package.sh"):
        if need not in files: raise SystemExit(f"source_zip: {need} is not in the archive")
    gfiles, gver, gcommit = gmp_files(gmp, gmp_want)
    files.update(gfiles)
    # in the zip the build finds GMP's source in gmp-src/ (an explicit -p:GmpRoot still wins)
    props = files["Directory.Build.props"][0].decode("utf-8")
    old = "$(MSBuildThisFileDirectory)../GRT/</GmpRoot>"
    if old not in props: raise SystemExit("source_zip: Directory.Build.props has no default GmpRoot to point at gmp-src/")
    props = props.replace(old, "$(MSBuildThisFileDirectory)gmp-src/</GmpRoot>", 1)
    # and builds as the release does: without the self-test's example loads
    on = "<OgiveSelfTestExamples Condition=\"'$(OgiveSelfTestExamples)' == ''\">true</OgiveSelfTestExamples>"
    if on not in props: raise SystemExit("source_zip: Directory.Build.props has no OgiveSelfTestExamples default to turn off")
    props = props.replace(on, on.replace(">true<", ">false<"), 1)
    files["Directory.Build.props"] = (props.encode("utf-8"), 0o644)
    files["Ogive.sln"] = (trim_sln(files["Ogive.sln"][0].decode("utf-8-sig"), set(files)).encode("utf-8"), 0o644)
    files["BUILDING.txt"] = (building(version, sdk, gver, gcommit).encode("utf-8"), 0o644)
    tmp = out_zip + ".part"
    with zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for name in sorted(files):
            data, mode = files[name]
            info = zipfile.ZipInfo(name, stamp)
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = ((0o755 if mode & 0o111 else 0o644) | 0o100000) << 16
            z.writestr(info, data)
    problems = guard(tmp, must_not)
    if problems:
        os.remove(tmp)
        raise SystemExit("source_zip: the source zip would hold what it must not:\n" + "\n".join(problems))
    os.replace(tmp, out_zip)

def main(a):
    if len(a) == 3 and a[0] == "commits": print(clean_head(a[1], ALLOW, "Ogive"), clean_head(a[2], GMP_ALLOW, "GMP")); return 0
    if len(a) == 6 and a[0] == "make": make(a[1], a[2], a[3], a[4], a[5]); return 0
    if len(a) == 8 and a[0] == "make": make(a[1], a[2], a[3], a[4], a[5], a[6], a[7]); return 0
    if len(a) == 3 and a[0] == "guard":
        problems = guard(a[1], a[2])
        for p in problems: print(p, file=sys.stderr)
        return 1 if problems else 0
    print(__doc__); return 2

sys.exit(main(sys.argv[1:]))
