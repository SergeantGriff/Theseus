# Progress

Theseus is built in nine stages. Each one has to pass its tests before the next one starts.

| Stage | What gets built | Status |
| --- | --- | --- |
| 1. Workshop | This project, the borrowed code, and a plain test window | **Passed**, December 31, 2026 (UTC) |
| 2. Scanner | The three Scan Methods, the extra patterns, and how a mod is judged | Not started |
| 3. Holding and Quarantine | Hold, release, quarantine, restore, block, close | Not started |
| 4. Service and protection | The background service, guard helper, Self-protection, firewall | Not started |
| 5. New abilities | Update check, Mod DNA, rule trial | Not started |
| 6. Updates and backups | Mod updates, old versions, game settings, crash pack | Not started |
| 7. Pages and notifications | Every page, notification, small window and the tray | Not started |
| 8. Installer | Install, update, repair, uninstall | Not started |
| 9. Full test | Everything together | Not started |

## Stage 1: what was proved

Tested on GitHub's Windows computers, Windows Server 2022 (build 20348) and Windows Server 2025 (build 26100), with the same results on both. [The test run](https://github.com/SergeantGriff/Theseus/actions/runs/52899842008)

- Theseus builds, installs, opens from the Start menu, shows its window, closes and uninstalls: 27 of 27 checks.
- A damaged installer refuses to install. An install that fails halfway puts everything back, also when an older copy was there.
- Uninstalling leaves no Theseus folder, shortcut, registry entry, startup entry, service, task or firewall rule, and needs no restart.
- The installer's file handling: 14 of 14 checks. The mod checker's own tests: 367 of 367. The borrowed files are exact copies.

**What failed on the way:** the first build. A setting meant for building without Windows kept the window from getting the parts it needs. It was removed.

**Not tested:**

- Normal Windows 10 or 11. GitHub lends out Windows Server, which is built from the same base.
- The Windows approval prompt. The test computers run everything as administrator, so it never shows.
- The installer's plain message boxes. The test installs quietly. Stage 8 replaces them with the drawn pages.
- A power cut in the middle of an install. That belongs to stage 8.

## For whoever continues

1. Read `docs/BLUEPRINT.md`, `docs/BUILDER-NOTES.md` and `docs/drawings/` first. The blueprint decides how Theseus behaves, the drawings decide how it looks and what it says.
2. Small fixes go in the table at the end of the blueprint. Nothing gets added or redesigned.
3. Push only with `scripts/push.sh`. It searches for anything personal first, and it needs the private word list from the owner's build kit or a new one: the owner's names, and anything else that points to them. That list never goes in this project.
4. Commit times are in UTC (`TZ=UTC`), under a name and email that aren't the owner's.
5. `scripts/build.ps1` builds everything on Windows. `scripts/test-stage1.ps1` is the stage 1 test. `.github/workflows/build.yml` runs both on every push. The test prints its pictures in the log, and `scripts/pictures_from_log.py` turns them back into files.
6. Without Windows, `Theseus.Core` and `Theseus.Tests` still build and run. If the package site can't be reached, run `dotnet restore src/Theseus.Tests --source EMPTY_FOLDER -p:NuGetAudit=false -p:DisableTransitiveFrameworkReferenceDownloads=true`, then `dotnet build src/Theseus.Tests -c Release --no-restore`. Never put that last setting in `Directory.Build.props`: it stops the window from building.

**Needed for stage 2, and not in this project:** the 87 mods for the "same results" test. They're the owner's, so they're only ever tested privately, never here. The fake bad mods have to be written again, because their source was missing from the build kit.
