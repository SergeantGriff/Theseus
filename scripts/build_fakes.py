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
import struct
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


# A .jar can hold two lists of files: one for a scanner, which goes to the place that's written at the end, and one for Java,
# which counts back from the end. These show a harmless mod to the one and a bad mod to the other.
def split(jar):
    end = jar.rfind(b"PK\5\6")
    count, size, start = struct.unpack_from("<HII", jar, end + 10)
    return jar[:start], jar[start : start + size], count


def moved(listed, by):
    listed, at = bytearray(listed), 0
    while at < len(listed):
        name, extra, comment = struct.unpack_from("<HHH", listed, at + 28)
        struct.pack_into("<I", listed, at + 42, struct.unpack_from("<I", listed, at + 42)[0] + by)
        at += 46 + name + extra + comment
    return bytes(listed)


def end_of(count, size, start, comment=b""):
    return struct.pack("<4sHHHHIIH", b"PK\5\6", 0, 0, count, count, size, start, len(comment)) + comment


def two_ends(good, bad):
    """The second end is hidden in the comment of the first one."""
    (good_files, good_list, good_count), (bad_files, bad_list, bad_count) = split(good), split(bad)
    files, shown = bad_files + good_files, moved(good_list, len(bad_files)) + bytes(8)
    return files + shown + bad_list + end_of(bad_count, len(bad_list), len(files) + len(shown), end_of(good_count, len(shown) - 8, len(files)) + b"\0")


def one_end(good, bad):
    """The end gives the place of the one list and the size of the other."""
    (good_files, good_list, good_count), (bad_files, bad_list, _) = split(good), split(bad)
    front = good_files + bytes(len(bad_files))
    bad_at = len(front) + len(good_list) + 8
    bad_list_at = bad_at + len(bad_files)
    return front + good_list + bytes(8) + bad_files + moved(bad_list, bad_at - (bad_list_at - len(front))) + end_of(good_count, len(bad_list), len(front))


def second_end(good, bad):
    """Everything fits for the normal end. Only Java also follows a note in front of it, to a second end for very big files."""
    (good_files, good_list, good_count), (bad_files, bad_list, bad_count) = split(good), split(bad)
    assert good_count == bad_count
    size = max(len(good_list), len(bad_list)) + 20

    def padded(listed, more=b""):
        last, comment = listed.rfind(b"PK\1\2"), bytes(size - len(listed) - len(more)) + more
        return listed[: last + 32] + struct.pack("<H", len(comment)) + listed[last + 34 :] + comment

    good_files += bytes(len(bad_files))
    good_at = len(good_files)
    bad_at = good_at + size + 22
    bad_list_at = bad_at + len(bad_files)
    big = struct.pack("<IQHHIIQQQQ", 0x06064B50, 44, 45, 45, 0, 0, good_count, good_count, size, good_at)
    note = struct.pack("<IIQI", 0x07064B50, 0, bad_list_at + size, 1)
    return good_files + padded(good_list, note) + end_of(good_count, size, good_at, bad_files + padded(moved(bad_list, bad_at - (bad_list_at - good_at))) + big)


def in_front(jar, more=b"\x89PNG\r\n\x1a\n"):
    """Java looks at the end, so it still opens this. Others look at the start, and see a picture."""
    files, listed, count = split(jar)
    return more + files + moved(listed, len(more)) + end_of(count, len(listed), len(more) + len(files))


def folder_name(jar):
    """Java loads code from a name that ends in a slash. Others skip it, because that's how folders are written."""
    with zipfile.ZipFile(io.BytesIO(jar)) as z:
        data = io.BytesIO()
        with zipfile.ZipFile(data, "w", zipfile.ZIP_DEFLATED) as to:
            for name in z.namelist():
                to.writestr(zipfile.ZipInfo(name + ("/" if name.endswith(".class") else ""), (2026, 1, 1, 0, 0, 0)), z.read(name), zipfile.ZIP_DEFLATED)
        return data.getvalue()


def false_size(jar):
    """Every file says that it's empty."""
    files, listed, count = split(jar)
    listed, at = bytearray(listed), 0
    while at < len(listed):
        name, extra, comment = struct.unpack_from("<HHH", listed, at + 28)
        struct.pack_into("<I", listed, at + 24, 0)
        at += 46 + name + extra + comment
    return files + bytes(listed) + end_of(count, len(listed), len(files))


# These two change the code itself. Java still runs it.
def constants(code):
    """Where each entry in the list at the start of the code begins and ends, and what it is."""
    sizes = {3: 5, 4: 5, 5: 9, 6: 9, 7: 3, 8: 3, 9: 5, 10: 5, 11: 5, 12: 5, 15: 4, 16: 3, 17: 5, 18: 5, 19: 3, 20: 3}
    count, at, entries, i = struct.unpack_from(">H", code, 8)[0], 10, {}, 1
    while i < count:
        kind = code[at]
        size = 3 + struct.unpack_from(">H", code, at + 1)[0] if kind == 1 else sizes[kind]
        entries[i] = (at, at + size, kind)
        at, i = at + size, i + (2 if kind in (5, 6) else 1)
    return count, entries, at


def long_letters(code):
    """Java code from before 2004 may use two bytes for a letter that fits in one. Others can't read those."""
    count, entries, end = constants(code)
    texts = {struct.unpack_from(">H", code, at + 1)[0] for at, _, kind in entries.values() if kind == 8}
    made = bytearray(code[:4] + struct.pack(">HHH", 0, 47, count))
    for i, (at, to, kind) in entries.items():
        if kind == 1 and i in texts:
            text = b"".join(bytes([0xC0 | c >> 6, 0x80 | c & 63]) for c in code[at + 3 : to])
            made += b"\1" + struct.pack(">H", len(text)) + text
        else:
            made += code[at:to]
    return bytes(made + code[end:])


def very_big(code, size=2_100_000):
    """An extra part at the end that nobody knows. Java skips it, and the mod checker stops before it has seen everything."""
    count, _, end = constants(code)
    name = b"\1" + struct.pack(">H", 4) + b"Junk"
    code = code[:8] + struct.pack(">H", count + 1) + code[10:end] + name + code[end:]

    def after(at):
        for _ in range(struct.unpack_from(">H", code, at)[0]):
            at += 6 + struct.unpack_from(">I", code, at + 4)[0]
        return at + 2

    at = end + len(name) + 6
    at += 2 + 2 * struct.unpack_from(">H", code, at)[0]
    for _ in range(2):  # its fields, and its methods
        count_here, at = struct.unpack_from(">H", code, at)[0], at + 2
        for _ in range(count_here):
            at = after(at + 6)
    return code[:at] + struct.pack(">H", struct.unpack_from(">H", code, at)[0] + 1) + code[at + 2 :] + struct.pack(">HI", count, size) + bytes(size)


def changed(name, change):
    path, code = one(name)
    return mod(name, more={path: change(code)})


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
    "says-its-files-are-empty.jar": (false_size(mod("KnownMalware")), "Quarantine"),
    "no-mod-id.jar": (mod("Downloader", with_id=False), "Quarantine"),
    "bad-mod-in-a-modpack.mrpack": (pack({"modrinth.index.json": json.dumps({"formatVersion": 1, "game": "minecraft", "versionId": "1", "name": "Fake Pack", "files": [], "dependencies": {}}), "overrides/mods/x.jar": downloader}), "Quarantine"),
    "bad-mod-in-a-curseforge-pack.zip": (pack({"manifest.json": json.dumps({"manifestType": "minecraftModpack", "name": "Fake Pack", "version": "1", "files": []}), "overrides/mods/x.jar": thief}), "Quarantine"),
    "fake-library.jar": (mod("UsesGson", more={"META-INF/jars/lib.jar": fake_gson}), "Suspicious"),
    "damaged-download.jar": (downloader[: len(downloader) // 2], "Hold"),
    "not-a-mod.jar": (b"This is only text. " * 50, "Hold"),
    "two-lists-two-ends.jar": (two_ends(mod("Clean"), downloader), "Hold"),
    "two-lists-one-end.jar": (one_end(mod("Clean"), mod("KnownMalware")), "Hold"),
    "two-lists-second-end.jar": (second_end(mod("Clean"), downloader), "Hold"),
    "two-lists-packed-inside.jar": (mod("Clean", more={"META-INF/jars/lib.jar": two_ends(mod("Clean"), thief)}), "Hold"),
    "code-named-like-a-folder.jar": (folder_name(downloader), "Hold"),
    "something-in-front.jar": (in_front(mod("TokenThief")), "Quarantine"),
    "mod-hidden-in-a-picture.jar": (mod("Clean", more={"META-INF/jars/lib.jar": in_front(thief)}), "Hold"),
    "mod-hidden-after-a-text.jar": (mod("Clean", more={"assets/fake/lib.json": in_front(thief, b'{"a": 1}')}), "Hold"),
    "letters-written-long.jar": (changed("KnownMalware", long_letters), "Quarantine"),
    "nothing-found-but-letters-written-long.jar": (changed("Clean", long_letters), "Hold"),
    "code-far-too-big.jar": (changed("TokenThief", very_big), "Hold"),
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
