#!/bin/sh
# The only way work leaves for GitHub: search for anything personal first, then push.
#   THESEUS_PRIVATE_WORDS=/some/file/outside/this/project scripts/push.sh
set -e
cd "$(git rev-parse --show-toplevel)"
if [ -z "$THESEUS_PRIVATE_WORDS" ] || [ ! -s "$THESEUS_PRIVATE_WORDS" ]; then
  echo "Set THESEUS_PRIVATE_WORDS to the private word list first. Without it, names can't be searched for."
  exit 1
fi
if [ -n "$(git status --porcelain)" ]; then echo "Commit everything first."; exit 1; fi
python3 -I scripts/check_private.py
git push -u origin main
