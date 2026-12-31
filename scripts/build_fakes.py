#!/usr/bin/env python3
"""Builds the harmless fake mods in tests/fake-mods into a folder, and lists what should happen to each one.

    python scripts/build_fakes.py FOLDER

It needs javac (Java 17 or newer). The checker's own test mods are copied out of its tests as well.
"""
import base64
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(ROOT, "tests", "fake-mods")
out = os.path.abspath(sys.argv[1])
shutil.rmtree(out, ignore_errors=True)
os.makedirs(out)


def javac():
    for home in (os.environ.get("JAVA_HOME_21_X64"), os.environ.get("JAVA_HOME_17_X64"), os.environ.get("JAVA_HOME")):
        if home:
            for name in ("javac.exe", "javac"):
                if os.path.exists(os.path.join(home, "bin", name)):
                    return os.path.join(home, "bin", name)
    return shutil.which("javac") or sys.exit("javac is missing")


def java_files(folder):
    return [os.path.join(at, n) for at, _, names in os.walk(folder) for n in sorted(names) if n.endswith(".java")]


work = tempfile.mkdtemp(prefix="theseus-fakes-")
classes = {}
try:
    subprocess.run([javac(), "--release", "17", "-nowarn", "-Xlint:none", "-d", work, *java_files(os.path.join(SOURCE, "stubs")), *java_files(os.path.join(SOURCE, "mods"))], check=True)
    for at, _, names in os.walk(work):
        for n in names:
            path = os.path.join(at, n)
            with open(path, "rb") as f:
                classes[os.path.relpath(path, work).replace(os.sep, "/")] = f.read()
finally:
    shutil.rmtree(work, ignore_errors=True)


def pack(files):
    """Always the same bytes for the same content."""
    data = io.BytesIO()
    with zipfile.ZipFile(data, "w", zipfile.ZIP_DEFLATED) as z:
        for name, content in files.items():
            z.writestr(zipfile.ZipInfo(name, (2026, 1, 1, 0, 0, 0)), content if isinstance(content, bytes) else content.encode(), zipfile.ZIP_DEFLATED)
    return data.getvalue()


def one(name):
    return next((k, v) for k, v in classes.items() if k.endswith("/" + name + ".class"))


def mod(name, kind="main", more=None, with_id=True):
    path, code = one(name)
    about = {"schemaVersion": 1, "id": "fake_" + name.lower(), "version": "1.0.0", "name": "Fake " + name, "entrypoints": {kind: [path[:-6].replace("/", ".")]}}
    if more and "META-INF/jars/lib.jar" in more:
        about["jars"] = [{"file": "META-INF/jars/lib.jar"}]
    return pack({**({"fabric.mod.json": json.dumps(about)} if with_id else {}), path: code, **(more or {})})


downloader, thief = mod("Downloader", "preLaunch"), mod("BrowserThief")
gson_path, gson_code = one("FakeGson")
fake_gson = pack({"fabric.mod.json": json.dumps({"schemaVersion": 1, "id": "com_google_code_gson_gson", "version": "2.11.0", "name": "gson"}), gson_path: gson_code})
clean_path, clean_code = one("Clean")

# What has to happen when VirusTotal finds nothing and Modrinth knows the file, so only the Theseus scanner can catch it.
fakes = {
    "clean.jar": (mod("Clean"), "Clean"),
    "downloads-and-runs-code.jar": (downloader, "Quarantine"),
    "steals-login-token.jar": (mod("TokenThief"), "Quarantine"),
    "opens-browser-logins.jar": (thief, "Quarantine"),
    "searches-browser-passwords.jar": (mod("PasswordSearch"), "Quarantine"),
    "opens-filezilla-logins.jar": (mod("FileZillaThief"), "Quarantine"),
    "names-known-malware.jar": (mod("KnownMalware"), "Quarantine"),
    "bad-mod-packed-inside.jar": (mod("Clean", more={"META-INF/jars/lib.jar": downloader}), "Quarantine"),
    "bad-mod-hidden-as-a-sound.jar": (mod("Clean", more={"assets/fake/sounds/ambient.dat": thief}), "Quarantine"),
    "bad-mod-two-levels-down.jar": (mod("Clean", more={"META-INF/jars/lib.jar": mod("Clean", more={"META-INF/jars/lib.jar": thief})}), "Quarantine"),
    "no-mod-id.jar": (mod("Downloader", with_id=False), "Quarantine"),
    "bad-mod-in-a-modpack.mrpack": (pack({"modrinth.index.json": json.dumps({"formatVersion": 1, "game": "minecraft", "versionId": "1", "name": "Fake Pack", "files": [], "dependencies": {}}), "overrides/mods/x.jar": downloader}), "Quarantine"),
    "bad-mod-in-a-curseforge-pack.zip": (pack({"manifest.json": json.dumps({"manifestType": "minecraftModpack", "name": "Fake Pack", "version": "1", "files": []}), "overrides/mods/x.jar": thief}), "Quarantine"),
    "fake-library.jar": (mod("UsesGson", more={"META-INF/jars/lib.jar": fake_gson}), "Suspicious"),
    "damaged-download.jar": (downloader[: len(downloader) // 2], "Hold"),
    "not-a-mod.jar": (b"This is only text. " * 50, "Hold"),
    "unpacks-to-far-too-much.jar": (mod("Clean", more={"data/huge.json": b"\0" * (300 << 20)}), "Hold"),
}
expected = {}
for name, (data, outcome) in fakes.items():
    with open(os.path.join(out, name), "wb") as f:
        f.write(data)
    expected[name] = outcome

# The mod checker's author made harmless mods too. They sit inside its tests as text.
author = os.path.join(out, "from-the-checker")
os.makedirs(author)
count = 0
tests = os.path.join(ROOT, "borrowed", "mod-checker", "tests")
for name in sorted(os.listdir(tests)):
    if name.endswith(".cjs"):
        with open(os.path.join(tests, name), encoding="utf-8") as f:
            for key, data in re.findall(r'"([\w-]+)"\s*:\s*"(UEsDB[A-Za-z0-9+/=]+)"', f.read()):
                with open(os.path.join(author, f"{name.split('.')[0]}--{key}.jar"), "wb") as j:
                    j.write(base64.b64decode(data))
                count += 1
with open(os.path.join(out, "expected.json"), "w", encoding="utf-8") as f:
    json.dump(expected, f, indent=1)
print(f"Built {len(fakes)} fake mods, and copied {count} from the mod checker's tests.")
