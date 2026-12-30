# Borrowed code

These files are exact copies from other open-source projects. Nobody edits them here. When Theseus changes something, the changed version goes in `src/` and says at the top where it came from.

| Folder | From | Commit | What's here |
| --- | --- | --- | --- |
| `rempart/` | https://github.com/Mitras310/Rempart | de787ed | The files that the builder notes name, and its installer. Comments are in French. |
| `mod-checker/` | https://github.com/Eabusham2/Minecraft-mod-malware-checker | 65a9871 | The whole mod checker and its own tests |
| `jneedle/` | https://github.com/KosmX/jneedle | b8d3ed1 | Its malware patterns, which include nekodetector's |
| `jsus/` | https://github.com/NeRdTheNed/jSus | 090cbef | Its list of what malware tries to steal |

The Minecraft Font is in `assets/fonts/`. simplewall is credited already, and the small parts it's needed for get added in stage 4.

`SHA256SUMS` holds the fingerprint of every file. `scripts/check_borrowed.py` compares them on every build, so a changed or missing file stops it.

Each project keeps its own license, in its folder and in `licenses/`.
