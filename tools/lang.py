#!/usr/bin/env python3
"""Keeps the 27 language files in step.

  lang.py set Key "English text"   add or change a key: English in en.json, and English as a stand-in in the
                                   others until it is translated (the key is noted in tools/lang-pending.txt)
  lang.py rm Key [Key...]          remove keys from every language
  lang.py mv Old New               rename a key in every language, keeping its translations
  lang.py put <code> Key "text"    set one language's text (clears the pending note when none is left)
  lang.py pending                  list keys still waiting for a translation, per language
"""
import glob, json, os, sys

here = os.path.dirname(os.path.abspath(__file__))
lang = os.path.join(here, "..", "src", "Ogive", "Lang")
pending_path = os.path.join(here, "lang-pending.txt")

def load(code): return json.load(open(os.path.join(lang, code + ".json"), encoding="utf-8"))
def save(code, d):
    with open(os.path.join(lang, code + ".json"), "w", encoding="utf-8") as f:
        json.dump(d, f, ensure_ascii=False, indent=2); f.write("\n")
def codes(): return sorted(os.path.basename(p)[:-5] for p in glob.glob(os.path.join(lang, "*.json")))
def pending(): return [l.strip() for l in open(pending_path, encoding="utf-8")] if os.path.exists(pending_path) else []
def write_pending(keys):
    keys = sorted(set(keys))
    if keys: open(pending_path, "w", encoding="utf-8").write("\n".join(keys) + "\n")
    elif os.path.exists(pending_path): os.remove(pending_path)

def main(a):
    if not a: print(__doc__); return 1
    cmd = a[0]
    if cmd == "set":
        key, text = a[1], a[2]
        for c in codes():
            d = load(c); d[key] = text; save(c, d)
        write_pending(pending() + [key])
    elif cmd == "rm":
        for c in codes():
            d = load(c)
            for k in a[1:]: d.pop(k, None)
            save(c, d)
        write_pending([k for k in pending() if k not in a[1:]])
    elif cmd == "mv":
        for c in codes():
            d = load(c); d = {(a[2] if k == a[1] else k): v for k, v in d.items()}; save(c, d)
        write_pending([a[2] if k == a[1] else k for k in pending()])
    elif cmd == "put":
        d = load(a[1]); d[a[2]] = a[3]; save(a[1], d)
    elif cmd == "pending":
        en = load("en")
        for k in pending(): print(k, "=", en.get(k))
    else: print(__doc__); return 1
    return 0

sys.exit(main(sys.argv[1:]))
