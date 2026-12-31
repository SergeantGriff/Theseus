# Progress

Theseus is built in nine stages. Each one has to pass its tests before the next one starts.

| Stage | What gets built | Status |
| --- | --- | --- |
| 1. Workshop | This project, the borrowed code, and a plain test window | Written, waiting for its Windows test |
| 2. Scanner | The three Scan Methods, the extra patterns, and how a mod is judged | Not started |
| 3. Holding and Quarantine | Hold, release, quarantine, restore, block, close | Not started |
| 4. Service and protection | The background service, guard helper, Self-protection, firewall | Not started |
| 5. New abilities | Update check, Mod DNA, rule trial | Not started |
| 6. Updates and backups | Mod updates, old versions, game settings, crash pack | Not started |
| 7. Pages and notifications | Every page, notification, small window and the tray | Not started |
| 8. Installer | Install, update, repair, uninstall | Not started |
| 9. Full test | Everything together | Not started |

## Stage 1: where it stands

**Done:** the license and credits, the blueprint and drawings, the borrowed code, the test window, an installer that can put it on and take it off, and the test that proves it on Windows.

**Not proven yet:** nothing has run on Windows. On December 30, 2026 GitHub had an outage that kept its test computers from starting ([its report](https://www.githubstatus.com/incidents/7tc25rmr251l)). The installer and the window have never been opened.

**Next:** when "Build and test" has run, fix whatever it finds. Stage 1 passes when both Windows versions are green.

## For whoever continues

1. Read `docs/BLUEPRINT.md`, `docs/BUILDER-NOTES.md` and `docs/drawings/` first. The blueprint decides how Theseus behaves, the drawings decide how it looks and what it says.
2. Small fixes go in the table at the end of the blueprint. Nothing gets added or redesigned.
3. Push only with `scripts/push.sh`. It searches for anything personal first, and it needs the private word list from the owner's build kit or a new one: the owner's names, and anything else that points to them. That list never goes in this project.
4. Commit times are in UTC (`TZ=UTC`), under a name and email that aren't the owner's.
5. `scripts/build.ps1` builds everything on Windows. `scripts/test-stage1.ps1` is the stage 1 test. `.github/workflows/build.yml` runs both on every push.
6. Without Windows, `Theseus.Core` and `Theseus.Tests` still build and run. If the package site can't be reached, run `dotnet restore src/Theseus.Tests --source EMPTY_FOLDER -p:NuGetAudit=false -p:DisableTransitiveFrameworkReferenceDownloads=true`, then `dotnet build src/Theseus.Tests -c Release --no-restore`. Never put that last setting in `Directory.Build.props`: it stops the window from building.

**Needed for stage 2, and not in this project:** the 87 mods for the "same results" test. They're the owner's, so they're only ever tested privately, never here. The fake bad mods have to be written again, because their source was missing from the build kit.
