#!/usr/bin/env python3
"""Writes THIRD-PARTY-NOTICES.txt for a build, from its deps.json files and the NuGet packages' own licences.

  notices.py <out file> <deps.json> [<deps.json> ...]

Ogive is GPL-3.0-only (LICENSE.txt); this file lists every NuGet package a build ships, with its
licence as the package states it (the nuspec's licence expression or licence file) and the copyright lines, then the
licence texts: MIT once with every holder's line, Apache-2.0 from packaging/licences, the Inter font's SIL OFL 1.1, and
each package's own LICENSE and THIRD-PARTY-NOTICES files word for word (once each, however many packages carry the same
text). Project references (Ogive, GMP's Grt.*) are not packages: LICENSE.txt and GMP-NOTICE.txt cover them.

It fails (exit 1, nothing written) on a package it cannot find in the NuGet cache ($NUGET_PACKAGES, else
~/.nuget/packages) or a licence it does not know, so a new package cannot ship without its notice. A package whose
nuspec points at a licence file passes only when FILE_LICENCES lists that package with that very file text (its sha256,
line ends made \n): a new package, or a licence file that changed, stops the build until someone has read it and
added its hash."""
import hashlib, json, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
KNOWN = {"MIT", "Apache-2.0"}
# packages whose nuspec has no copyright line: the holders from the project's own licence file
COPYRIGHT = {"QRCoder": ["Copyright (c) 2013-2025 Raffael Herrmann", "Copyright (c) 2024-2025 Shane Krueger"]}
# the Inter typeface inside Avalonia.Fonts.Inter is under the SIL Open Font License 1.1, not the package's MIT
FONTS = {"Avalonia.Fonts.Inter": ("Inter typeface", "OFL-1.1", "Inter-OFL-1.1.txt")}
# packages whose licence is a file in the package, read and found GPL-3.0-compatible: package id -> {sha256 of the
# file's text (as read() gives it): what it is}. Any other package or text with a file licence is refused.
FILE_LICENCES = {
    "Avalonia.Angle.Windows.Natives": {"9844c04b89eb2c53d9f9536fd6aeca21e13756e92a4b288099c1eaf090039b08": "ANGLE, BSD-3-Clause"},
}
NOTES = {"SQLitePCLRaw.lib.e_sqlite3": "carries SQLite itself, which is in the public domain"}

MIT = """Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE."""

HEAD = """Ogive - Copyright (c) 2026 XquiziT Arms

Ogive is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License,
version 3 only (GPL-3.0-only), as published by the Free Software Foundation. It comes with no warranty. The licence
text is LICENSE.txt beside this file. Ogive is built on GMP's engine and core, compiled from GMP's source; GMP's notice
is GMP-NOTICE.txt.


Third-party components
======================
Ogive ships with these components, each under its own licence as its NuGet package states it. The licence texts
follow the list."""

RULE = "-" * 100 + "\n"


def tag(xml, name):
    m = re.search(r"<%s(?:\s[^>]*)?>([^<]*)</%s>" % (name, name), xml)
    return m.group(1).strip() if m else ""


def read(path):
    with open(path, encoding="utf-8-sig", errors="replace") as f:
        return f.read().replace("\r\n", "\n").strip("\n")


def packages(deps_files):
    seen = {}
    for p in deps_files:
        with open(p, encoding="utf-8-sig") as f:
            libs = json.load(f).get("libraries", {})
        for key, lib in libs.items():
            if lib.get("type") not in ("package", "runtimepack"): continue
            name, version = key.split("/", 1)
            if lib["type"] == "runtimepack" and name.startswith("runtimepack."): name = name[len("runtimepack."):]
            seen[(name, version)] = lib.get("path") or f"{name.lower()}/{version}"
    return sorted(seen.items(), key=lambda kv: kv[0][0].lower())


def main(a):
    if len(a) < 2: print(__doc__); return 1
    out, deps = a[0], a[1:]
    cache = os.environ.get("NUGET_PACKAGES") or os.path.join(os.path.expanduser("~"), ".nuget", "packages")
    rows, mit, apache, files, fonts = [], [], [], {}, []
    for (name, version), rel in packages(deps):
        folder = os.path.join(cache, rel.replace("/", os.sep))
        if not os.path.isdir(folder): folder = os.path.join(cache, name.lower(), version)
        specs = [f for f in os.listdir(folder) if f.endswith(".nuspec")] if os.path.isdir(folder) else []
        if not specs:
            print(f"notices.py: {name} {version} is not in the NuGet cache ({cache})", file=sys.stderr); return 1
        xml = read(os.path.join(folder, specs[0]))
        lic = re.search(r'<license\s+type="(expression|file)"\s*>([^<]*)</license>', xml)
        holders = COPYRIGHT.get(name) or [tag(xml, "copyright") or "Copyright (c) " + (tag(xml, "authors") or name)]
        holders = [h if re.match(r"(?i)copyright|\(c\)|©", h) else "Copyright (c) " + h for h in holders]
        own = sorted(f for f in os.listdir(folder) if re.match(r"(?i)(licen[cs]e|third-?party-?notices)(\.(txt|md))?$", f))
        if lic and lic.group(1) == "expression":
            kind = lic.group(2).strip()
            if kind not in KNOWN:
                print(f"notices.py: {name} {version} has a licence this script does not know: {kind}", file=sys.stderr); return 1
            (mit if kind == "MIT" else apache).append(f"{name} {version}: " + "; ".join(holders))
        elif lic and lic.group(1) == "file":
            kind = "its own licence (" + lic.group(2).strip() + ")"
            if not os.path.isfile(os.path.join(folder, lic.group(2).strip())):
                print(f"notices.py: {name} {version}: its licence file {lic.group(2)} is missing", file=sys.stderr); return 1
            h = hashlib.sha256(read(os.path.join(folder, lic.group(2).strip())).encode()).hexdigest()
            if h not in FILE_LICENCES.get(name, {}):
                print(f"notices.py: {name} {version}: its licence file {lic.group(2).strip()} is not one this script knows "
                      f"(sha256 {h}); read it, and if it may ship with GPL-3.0-only code add it to FILE_LICENCES", file=sys.stderr); return 1
        else:
            print(f"notices.py: {name} {version} states no licence", file=sys.stderr); return 1
        for f in own:
            text = read(os.path.join(folder, f))
            h = hashlib.sha256(text.encode()).hexdigest()
            files.setdefault(h, [f, text, []])[2].append(f"{name} {version}")
        note = NOTES.get(name)
        rows.append(f"  {name} {version} - {kind} - {'; '.join(holders)}" + (f" ({note})" if note else ""))
        if name in FONTS:
            what, flic, text = FONTS[name]
            rows.append(f"  {what} (inside {name}) - {flic} - see the {flic} text below")
            fonts.append((what, name, read(os.path.join(HERE, "licences", text))))
    parts = [HEAD, "\n".join(rows)]
    if mit:
        parts.append(RULE + "MIT License, for the components marked MIT above. Their copyright lines:\n\n"
                     + "\n".join("  " + m for m in mit) + "\n\n" + MIT)
    if apache:
        parts.append(RULE + "Apache License 2.0, for the components marked Apache-2.0 above. Their copyright lines:\n\n"
                     + "\n".join("  " + m for m in apache) + "\n\n" + read(os.path.join(HERE, "licences", "Apache-2.0.txt")))
    for what, name, text in fonts:
        parts.append(RULE + f"SIL Open Font License 1.1, for the {what} inside {name}:\n\n" + text)
    for f, text, owners in files.values():
        parts.append(RULE + f"{f}, as shipped in the package of " + ", ".join(owners) + ":\n\n" + text)
    body = "\n\n".join(parts) + "\n"
    with open(out, "w", encoding="utf-8", newline="\n") as f: f.write(body)
    return 0


sys.exit(main(sys.argv[1:]))
