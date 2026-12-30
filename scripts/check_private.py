#!/usr/bin/env python3
"""Search this project for anything personal. Run it before every push.

    python scripts/check_private.py [--words FILE]

It looks at every file git knows about and at the whole commit history: names, email addresses, PC paths, keys,
logs, programs and mods. Private words (such as a real name) must never be written in this project, so they come from
a file kept somewhere else: --words FILE, or the THESEUS_PRIVATE_WORDS setting. One word or phrase per line.

Exit code 0 means nothing was found. Exit code 1 means something was, and nothing should be pushed.
"""
import argparse
import os
import re
import subprocess
import sys

EMAIL = re.compile(r"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")
USER_PATH = re.compile(r"[A-Za-z]:\\+Users\\+([A-Za-z0-9_.-]+)|/(?:home|Users)/([A-Za-z0-9_.-]+)")
KEYS = [
    ("GitHub key", re.compile(r"\b(?:gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{60,})")),
    ("private key", re.compile(r"-----BEGIN [A-Z ]*PRIVATE KEY-----\s*[A-Za-z0-9+/=]{20,}")),
    ("AWS key", re.compile(r"\bAKIA[0-9A-Z]{16}\b")),
    ("API key", re.compile(r"\bsk-[A-Za-z0-9_-]{32,}")),
    # A VirusTotal key is 64 letters and digits, exactly like a SHA-256 fingerprint, so only one next to its name counts.
    ("VirusTotal key", re.compile(r"(?i)(?:x-apikey|vt_?key|virustotal[_ ]?key)\W{1,6}[0-9a-f]{64}\b")),
    ("CurseForge key", re.compile(r"\$2[aby]\$10\$[A-Za-z0-9./]{53}")),
]
# Never part of this project, whatever is inside.
BAD_NAMES = re.compile(r"(?i)(^|/)private/|\.(jar|mrpack|log|exe|dll|msi|zip|7z|pfx|p12|snk|pem|key|dmp)$|(^|/)(latest|debug)\.log")
OK_USERS = {"you", "claude", "runneradmin", "public", "username", "user", "name", "me", "example"}
OK_COMMITTERS = {"noreply@anthropic.com"}
OK_EMAIL = re.compile(r"(?i)(@example\.(com|org|net)|\.example)$")


def git(*args, binary=False):
    out = subprocess.run(["git", *args], check=True, capture_output=True).stdout
    return out if binary else out.decode("utf-8", "replace")


def look(where, text, words, found, borrowed):
    low = text.lower()
    for word in words:
        if word in low:
            line = low[: low.index(word)].count("\n") + 1
            found.append(f"{where}:{line}: a private word")
    for kind, rx in KEYS:
        for m in rx.finditer(text):
            found.append(f"{where}:{text[:m.start()].count(chr(10)) + 1}: looks like a {kind}")
    if borrowed:
        return  # published by someone else already: their addresses and sample paths are not the owner's
    for m in EMAIL.finditer(text):
        if not OK_EMAIL.search(m.group()) and m.group().lower() not in OK_COMMITTERS:
            found.append(f"{where}:{text[:m.start()].count(chr(10)) + 1}: an email address")
    for m in USER_PATH.finditer(text):
        if (m.group(1) or m.group(2)).lower() not in OK_USERS:
            found.append(f"{where}:{text[:m.start()].count(chr(10)) + 1}: a path from someone's PC")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--words", default=os.environ.get("THESEUS_PRIVATE_WORDS"))
    args = ap.parse_args()
    words = []
    if args.words:
        with open(args.words, encoding="utf-8") as f:
            words = [w.strip().lower() for w in f if w.strip()]
        if not words:
            sys.exit("The private word list is empty.")

    root = git("rev-parse", "--show-toplevel").strip()
    os.chdir(root)
    found, count = [], 0
    names = [n for n in git("ls-files", "-z", "--cached", "--others", "--exclude-standard").split("\0") if n]
    for name in names:
        if not os.path.exists(name):
            continue
        count += 1
        if BAD_NAMES.search(name):
            found.append(f"{name}: this kind of file doesn't belong here")
        with open(name, "rb") as f:
            data = f.read()
        text = data.decode("utf-8", "replace") if b"\0" not in data[:8000] else data.decode("latin-1")
        borrowed = name.startswith(("borrowed/", "licenses/")) or b"\0" in data[:8000]
        look(name, text, words, found, borrowed)
        look("the file name " + name, name, words, found, True)
        if data[:2] == b"MZ" or data[:4] == b"PK\x03\x04":
            found.append(f"{name}: a program or archive under another name")

    commits = 0
    if subprocess.run(["git", "rev-parse", "-q", "--verify", "HEAD"], capture_output=True).returncode == 0:
        for record in git("log", "--all", "--format=%H%x1f%an%x1f%ae%x1f%cn%x1f%ce%x1f%ai%x1f%B%x1e").split("\x1e"):
            part = record.strip("\n").split("\x1f")
            if len(part) < 7:
                continue
            commits += 1
            sha, an, ae, cn, ce, when, body = part
            look(f"commit {sha[:7]}", "\n".join((an, cn, body)), words, found, True)
            for mail in (ae.lower(), ce.lower()):
                if mail not in OK_COMMITTERS and not mail.endswith("@users.noreply.github.com"):
                    found.append(f"commit {sha[:7]}: written with a real email address")
            if not when.endswith("+0000"):
                found.append(f"commit {sha[:7]}: its time gives away a time zone")
        # Old versions of files stay readable forever, so what was removed later still counts.
        history = git("log", "--all", "-p", "--no-color", "--format=", "--no-ext-diff", "--no-textconv")
        look("an older version of a file", history, words, found, True)

    for line in found[:200]:
        print("FOUND  " + line)
    print(f"{'STOP' if found else 'OK'}: looked at {count} files and {commits} commits, "
          f"{'with' if words else 'WITHOUT'} the private word list. {len(found)} found.")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main())
