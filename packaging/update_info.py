#!/usr/bin/env python3
"""Writes update.info, the small file Ogive's update check reads, from a release's What's new.

  update_info.py <docs/whats-new-<v>.md> <version> <out file>

The file is attached to each GitHub release, beside the zips, so
https://github.com/XquiziT-Arms/Ogive/releases/latest/download/update.info always gives the newest one. Its form is
the one UpdateInfo.Parse reads:

  Ogive <version>
  ======
  <the release's notes as plain text>

The notes are the What's new file without its "# What's new" title and its closing "Tests: ..." line, with ** and
backticks taken out; a bullet's wrapped lines are joined into one line. It fails (exit 1, nothing written) when the What's new file is
missing or its title names another version, so a release cannot go out with last release's notes."""
import os, re, sys


def notes(text, version):
    lines = text.replace("\r\n", "\n").replace("\r", "\n").split("\n")
    while lines and not lines[0].strip():
        lines.pop(0)
    if not lines or not lines[0].startswith("# What's new"):
        raise ValueError("the What's new file does not start with its '# What's new' title")
    if not re.search(r"\b" + re.escape(version) + r"\s*$", lines[0]):
        raise ValueError(f"the What's new title is not for {version}: {lines[0]}")
    lines = lines[1:]
    while lines and not lines[-1].strip():
        lines.pop()
    if lines and lines[-1].startswith("Tests:"):
        lines.pop()
    # a bullet's wrapped lines (indented) join the bullet, so the pop-up wraps them to its own width
    joined = []
    for line in lines:
        if joined and line.startswith("  ") and line.strip() and joined[-1].strip():
            joined[-1] = joined[-1].rstrip() + " " + line.strip()
        else:
            joined.append(line)
    body = "\n".join(joined).replace("**", "").replace("`", "")
    return body.strip("\n")


def main(argv):
    if len(argv) != 4:
        print(__doc__.split("\n\n")[1], file=sys.stderr)
        return 2
    md, version, out = argv[1], argv[2], argv[3]
    if not re.fullmatch(r"\d+(\.\d+){1,7}", version):
        print(f"update_info: not a version: {version}", file=sys.stderr)
        return 1
    try:
        with open(md, encoding="utf-8") as f:
            body = notes(f.read(), version)
    except (OSError, ValueError) as e:
        print(f"update_info: {e}", file=sys.stderr)
        return 1
    text = f"Ogive {version}\n======\n{body}\n"
    if len(text.encode("utf-8")) > 64 * 1024:   # UpdateInfo.MaxBytes: the check would refuse it
        print("update_info: the notes are longer than the check reads (64 KB)", file=sys.stderr)
        return 1
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
