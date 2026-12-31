#!/usr/bin/env python3
"""Turn the pictures that a test printed in GitHub's log back into files: pictures_from_log.py LOG FOLDER"""
import base64
import os
import re
import sys

parts = {}
with open(sys.argv[1], encoding="utf-8", errors="replace") as f:
    for m in re.finditer(r"PICTURE ([A-Za-z0-9-]+\.png) ([A-Za-z0-9+/=]+)", f.read()):
        parts.setdefault(m.group(1), []).append(m.group(2))
os.makedirs(sys.argv[2], exist_ok=True)
for name, text in parts.items():
    with open(os.path.join(sys.argv[2], name), "wb") as f:
        f.write(base64.b64decode("".join(text)))
    print(name)
