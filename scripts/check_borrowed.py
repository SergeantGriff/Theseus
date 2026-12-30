#!/usr/bin/env python3
"""Make sure the borrowed files are still exact copies. --write makes a new list after a reviewed update."""
import hashlib
import os
import sys

ROOT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
LIST = os.path.join(ROOT, "borrowed", "SHA256SUMS")
OURS = {"borrowed/README.md", "borrowed/SHA256SUMS"}


def files():
    for folder in ("borrowed", os.path.join("assets", "fonts")):
        for at, dirs, names in os.walk(os.path.join(ROOT, folder)):
            for name in names:
                path = os.path.join(at, name)
                short = os.path.relpath(path, ROOT).replace(os.sep, "/")
                if short not in OURS:
                    with open(path, "rb") as f:
                        yield short, hashlib.sha256(f.read()).hexdigest()


now = dict(files())
if "--write" in sys.argv:
    with open(LIST, "w", encoding="utf-8", newline="\n") as f:
        f.writelines(f"{sha}  {name}\n" for name, sha in sorted(now.items()))
    print(f"Wrote {len(now)} fingerprints.")
    sys.exit(0)

with open(LIST, encoding="utf-8") as f:
    want = {line[66:].rstrip("\n"): line[:64] for line in f if line.strip()}
bad = [f"changed: {n}" for n in want if n in now and now[n] != want[n]]
bad += [f"missing: {n}" for n in want if n not in now] + [f"not on the list: {n}" for n in now if n not in want]
print("\n".join(sorted(bad)))
print(f"{'STOP' if bad else 'OK'}: {len(want)} borrowed files, {len(bad)} problems.")
sys.exit(1 if bad else 0)
