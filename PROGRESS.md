# Progress

Theseus is built in nine stages. Each one has to pass its tests before the next one starts.

| Stage | What gets built | Status |
| --- | --- | --- |
| 1. Workshop | This project, the borrowed code, and a plain test window | **Passed**, December 31, 2026 (UTC) |
| 2. Scanner | The three Scan Methods, the extra patterns, and how a mod is judged | **Passed**, December 31, 2026 (UTC) |
| 3. Holding and Quarantine | Hold, release, quarantine, restore, block, close | **Passed**, December 31, 2026 (UTC) |
| 4. Service and protection | The background service, guard helper, Self-protection, firewall | **Passed**, December 31, 2026 (UTC) |
| 5. New abilities | Update check, Mod DNA, rule trial | **Passed**, January 1, 2027 (UTC), with one number higher than planned |
| 6. Updates and backups | Mod updates, old versions, game settings, crash pack | **Passed**, January 1, 2027 (UTC) |
| 7. Pages and notifications | Every page, notification, small window and the tray | **Passed**, January 1, 2027 (UTC), except that the owner still has to see the light theme |
| 8. Installer | Install, update, repair, uninstall | **Passed**, January 1, 2027 (UTC), except a first install with a real key |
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

## Stage 2: what was proved

Tested on the same two Windows computers, with the same results on both: 208 of 208 checks. [The test run](https://github.com/SergeantGriff/Theseus/actions/runs/52941559122)

- **Same results as the tested version.** All 94 of the owner's mods got exactly the same rating: 84 clean, 10 with a weak flag, none dangerous. That test ran privately, not here, because nobody's mods belong in this project. The mod checker author's 152 test mods got the same ratings too.
- **Every fake bad mod is caught.** 12 of the 17 fakes are dangerous in different ways, including hidden inside other mods and inside modpacks, and all are quarantined. The harmless one passes, the fake library is flagged, and the ones that can't be read are held.
- **How a mod is judged.** Every row of the blueprint's table, all 7 strictness levels, and trust.
- **The locked box.** What opens a mod has no administrator rights, can't save or change anything, can't start programs, and is stopped when it uses too much memory or time.
- **The real websites.** VirusTotal, Modrinth and CurseForge were asked without a key, and their answers are understood.

**What failed on the way:** a library rule gave one false alarm on a real mod, because its table was wrong about that library. Windows reported a stopped program with a different code than expected. The newer Node prints its test totals differently. All three are fixed.

**Not tested:**

- A real VirusTotal result with a real key, and a real CurseForge match. Both need the owner's keys, which never go in chat or in this project. The answers were tested with a pretend internet.
- Real malware. The bad mods are harmless imitations.

**Still open, on purpose:** the program with Theseus's own rules has no code for going online, but Windows doesn't block it yet. The firewall in stage 4 does that, and the test already prints whether it's reachable. The mod checker's part can't go online now.

## Stage 3: what was proved

Tested on the same two Windows computers, with the same results on both: 396 of 396 checks, which includes everything from stage 2. [The test run](https://github.com/SergeantGriff/Theseus/actions/runs/52957163004)

- **Every simulated crash and power cut ends safely.** Theseus gets killed at each of the 11 named stop points, then at every single step on the way (42 while holding and locking up, 10 while restoring), and 25 times at random. After each one, every good mod is back under its own name and the bad one is fully in Quarantine. With the two tests for damaged memory and the one for a second copy, that's all 13 of the prototype's crash tests and more.
- **Holding.** A new mod is held 1 to 2 seconds after it comes in, and goes back when it passes. The user's own disabled files, a launcher that puts a mod back, swapped files, files that are still downloading, links, and folders that disappear or lead into Windows are all handled.
- **Quarantine.** The locked copy is opened again and compared before the original goes. Restore puts back exactly the same file and trusts only that one. A mod that's in use is secured when Minecraft closes.
- **Blocking and closing.** A real Java program that behaves like Minecraft was started 10 times during a scan, in three ways. It was paused within about 30 ms and stopped every time before it did anything. When a running mod turned out to be bad, the game saved its world and closed. One that doesn't close is forced to.
- **The owner's 94 mods.** Privately: all of them were held and came back under their own names, unchanged. Making sure that none was changed took 0.2 seconds.

**What failed on the way:**

- Windows reported a new program too late at first, so the pretend Minecraft had already loaded its mods. Seven ways of listening were measured. Now it takes about 20 ms, and costs nothing while nothing starts.
- A mod that came in just before folder watching started was missed until the next look.
- A link in the mods folder was never held on Windows, because its size is 0 there.
- A saved table that was repaired from its copy lost that copy at the next save.
- If the user chose to keep a mod that was still in use, it would have been taken away anyway when Minecraft closed. Found while rereading the code.

**Not tested:**

- The real Minecraft with a real launcher. That needs an account, so it's for the owner's PC in stage 9.
- A real power cut. The tests kill the program, and everything is written to the disk before the next step.
- Normal Windows 10 or 11, as before.

**Still open, on purpose:** closing Minecraft works by clicking its X, and only a program on the user's own desktop can do that. The service in stage 4 isn't on the desktop, so it has to ask the tray program to do it.

**For stage 4:** the service has to do these things.

- Make one `MasterKey`, `ModKeeper`, `FolderWatch`, `GameGuard` and `JavaStarts`, and call `ModKeeper.Run`. `RealTimeTests` and `WindowsGameTests` show how they fit together.
- Start `JavaStarts` again when `Works` turns false, and call `ModKeeper.LookNow` when the PC wakes up.
- Touch the user's files with the user's own rights. All of that goes through `ModFile`, `PrivateCopy`, `Quarantine.Restore` and the folder listing in `ModKeeper`.
- Hand `ModKeeper.NoticeChanged` on to the window. The user's choices are the public methods in `ModKeeper.Choices.cs`.
- `Use my old version` in the blocking notification needs the saved versions from stage 6.

## Stage 4: what was proved

Tested on the same two Windows computers, with the same results on both: 489 of 489 checks, which includes everything from the stages before, 34 of 34 when installing and removing, and 59 of 59 in an attack on the installed program. [The test run](https://github.com/SergeantGriff/Theseus/actions/runs/53024308190)

The attack test does to Theseus what malware does to security programs, all with administrator rights:

- **Asking Windows to stop, change or delete it.** Windows refuses, for the service and the guard helper. Its files can't be changed, renamed or deleted while it runs, and its records can't be written to.
- **Ending it by force.** That takes the right to touch every program. The guard helper starts Theseus again in about a second and names the program that did it. With both ended at once, Windows starts both. With the guard helper frozen, Windows starts Theseus. A frozen Theseus is back after 2 minutes. The tray program comes back too.
- **Changing it.** Its startup entry, the Windows settings of both services, the whole registry entry of a service, traps that start another program in its place, the settings file, its firewall rules, and its program files while it was off: all of it was put back, and the user hears what was changed.
- **Cutting it off.** A firewall rule against Theseus is reported by its name, and so is a changed hosts file. The warning goes away when it's over. When something ends its watch for Minecraft's start, it watches again.
- **No false alarms.** A normal stop, an update, a pause, and a restart of Theseus itself never look like an attack.

Also proved:

- **The channel.** Only Theseus's own programs are listened to. A window with another program's code in it can't give orders. Everything in the blueprint's Approval column needs a yes that lasts 10 minutes, and 18 changes to settings were checked one by one.
- **The firewall.** Only the service goes online, and only encrypted. Nothing connects in. The window, the guard helper and the programs that open mods have no internet, which closes what stage 2 left open. Other programs notice nothing, and the rules are gone when Theseus stops.
- **The real work, now as a Windows service.** A bad mod in the mods folder and one in Downloads went to Quarantine. A game that started during a scan was stopped before it loaded a mod. A good new mod went in after its scan and still belongs to the user. What opens mods runs as Windows' low account.
- **What it costs.** All three programs together used less than 0.1% of the processor while idle. The service has about 25 MB of memory of its own.
- **Uninstalling** right after an attack leaves nothing behind.

**What failed on the way:**

- Settings that were saved only once had no second copy. A damaged file would have reset them.
- Another program could take the channel's name in a way that Theseus didn't report.
- Theseus didn't say which mods changed while it was off, because it looked at them before it compared.
- Windows went on collecting events for a Theseus that was ended by force, also after uninstalling.
- The first plan for telling one start of the PC from the next could be tricked by deleting a registry entry. Now it's a number that Windows itself counts. Found while rereading the code, like three smaller ones: the firewall never started when Windows' own part for it was late, removing every folder brought the default ones back, and "Start with Windows" did nothing while Self-protection was off.

**Not tested:**

- A real restart of the PC, safe mode and sleep. GitHub's computers can't be restarted during a test. How Theseus tells a restart from an attack was tested piece by piece.
- Windows' own approval window. On the test computers it never shows, because everything runs as administrator. That the right answer is needed and passed on was tested.
- Other security programs on the same PC. That's for the owner's PC in stage 9.
- Normal Windows 10 or 11, as before.

**Still open, on purpose:**

- New mods stay held without a VirusTotal key, and the installer only asks for one in stage 8. Until then the tests switch VirusTotal off in the saved settings.
- "Adjust by itself" (Performance page) comes with the pages in stage 7. Scans already run at the lowest priority.

**For the next stages:**

- `src/Theseus.Service/Protection.cs` puts everything together. A new ability gets started there, and the window reaches it through `Commands` in `src/Theseus.Core/Talk/Message.cs`. Anything that lowers the protection goes in `Protection.NeedsApproval` or `AppSettings.Lowers`.
- The user's files are only touched through `UserRights.Run`.
- Stage 7 draws the notices. What each one says is in `Notice.Facts`.

## Stage 5: what was proved

Tested on both Windows computers: 523 of 523 checks, 34 of 34 when installing and removing, and 59 of 59 attacks. [The test run](https://github.com/SergeantGriff/Theseus/actions/runs/53088509367). The numbers on real updates come from [a separate check](https://github.com/SergeantGriff/Theseus/actions/workflows/real-updates.yml) on the 25 most downloaded mods on Modrinth.

| | Research | Now |
| --- | --- | --- |
| Harmless updates that got a new ability | 1 of 183 | **9 of 203**, which are 3 different changes |
| Planted harmful code that shows a new ability | 90.9% | 91.4% |
| Mod DNA recognizes the next version | 143 of 144 | 203 of 203 |
| Mod DNA matches the wrong mod | 3 of 6,364 | 4 of 7,802 on private mods, 1 of 600 on public ones |

- **The first number is higher than planned.** All nine were looked at, and all nine are real new abilities, not mistakes in the rules. One mod (JEI) packed in a search library that can open connections, for 6 versions of Minecraft. Iris loads a Windows graphics file, and ModernFix looks in the folder where apps keep their settings. The user gets asked about those. Hiding them would hide malware that does the same.
- The code shapes are exactly the same as the research script's on every mod that could be compared. The abilities differ only where the blueprint's table says so.
- Scanning real mods gives the same ratings as before.
- The rule trial, the holding of updates and the learning are tested with pretend mods.

**What failed on the way:** a mod with a second new rule against it could have left the rule trial. An update that finished its scans before the old version was read, during the very first scan, wasn't compared. Trusting a mod could clear the warning of another one with the same name. All fixed.

**Not tested:** real malware that arrives as an update, and a real change of the scanning rules between two versions of Theseus.

**Who did what:** Claude planned it, wrote the update check, the rule trial and the connection with Quarantine, and checked everything. Grok 4.7 wrote `CodeShape.cs` and the cases in `CodeShapeTests.cs`. Claude made both smaller and closed a hole where a crafted mod could fill the memory. Qwen4 35B reviewed `ModKeeper.Learning.cs` and found two of the three mistakes above. Workers never had access to this project or to private files.

**For the next stages:**

- `ModKeeper.Learning.cs` has all three. `NoticeKind.NewAbility` carries what its notification needs in `Notice.Facts`: Version, Before, New, Connects and Libraries.
- Stage 6 can use `ScanRecord.New` for a downloaded update before it's swapped in.

## Stage 6: what was proved

Tested on both Windows computers, with the same results on both: 667 of 667 checks, 34 of 34 when installing and removing, and 67 of 67 with the installed Theseus, which includes the attacks. [The test run](https://github.com/SergeantGriff/Theseus/actions/runs/53103178757)

- **All 29 update checks pass on Windows.** They cover a good update, a malicious one, downloads that are cut off or changed on the way, a different mod under the same name, 12 sneaky file names, and a power cut at 9 points with the same and with another file name. Besides those points, the power was also cut at every single step of an update. There was never more than one version that Minecraft could load, and it always ended with exactly one.
- **A real update works.** The installed service found a newer Sodium on the real Modrinth, downloaded it, scanned it in the locked box, saved the old version and swapped it in, all by itself. In another test, Sodium and Iris, which need each other, were updated together and went back together.
- **Settings restore exactly**, byte for byte, also when the power goes out at any step. The settings from before a restore are saved first. A damaged copy is never used.
- **After a crash**, Theseus says which settings are different, in plain words, and "Automatic" puts them back. It recognizes an error number, a crash report, a crash of Java itself, and a PC that went down.
- **The crash pack** leaves out names, logins, IDs, mail addresses, server names and addresses, and keeps what explains the crash.
- Finding updates, mods that need each other, "Automatic", "Go back to the last version" and "Use my old version" are tested with pretend mods.

**What failed on the way:** clicking Update again on a mod whose new file had a forbidden name would have accepted that name. The update tests caught it. Two checks on Windows failed because of the tests themselves: a file's time was slightly behind the clock, and a test left a folder behind.

**Not tested:**

- An update check on CurseForge. It needs the owner's key. A mod from CurseForge only gets a link to its page.
- A crash report from a real Minecraft crash, and real settings files of a big modpack. The test game is a small imitation. That's for stage 9.
- Whether a mod still works after an update. Theseus checks the Minecraft version, the loader and which mods are needed, but not which exact versions of those.

**Who did what:** Claude wrote the updates, the swap, the old versions, the settings copies and the crash pack. Grok 4.7 wrote `SettingNames.cs` with its tests, and the tests in `SettingsReaderTests.cs`. Its reader for settings files passed those tests, but a crafted file could keep it busy for minutes, so Claude wrote a shorter one. Qwen4 35B reviewed the swap. Of its two findings, one was meant to be that way and the other can't happen. Workers never had access to this project or to private files.

**For the next stages:**

- `Commands` in `Message.cs` has everything the Mods and Backups pages need: updates, going back, copies, changes and the crash pack. The new notices are `ModUpdates` (Facts: Mods) and `SettingsChanged` (Facts: Game, Copy, Count, Changes, PutBack).
- `ModKeeper.OldOf` says whether the block window can show "Use my old version".
- The settings for this stage are in `AppSettings`. The two switches for notifications come with the other ones in stage 7.

## Stage 7: what was proved

Tested on both Windows computers, with the same results on both: 712 of 712 checks, 4,159 of 4,159 in the window, 32 of 32 when installing and removing, and 77 of 77 with the installed Theseus. [The test run](https://github.com/SergeantGriff/Theseus/actions/runs/53125824295)

- **Everything was compared with its drawing, side by side:** all pages, notifications and small windows, and the tray menu. The uninstall window and the installer's pages belong to stage 8. Small differences that stayed are in the table at the end of the blueprint.
- **Everything that can be clicked was clicked**, each time on a fresh copy, and did something. The only exceptions are the six buttons that open a file window of Windows itself. Everything has a name for screen readers, can be reached with the keyboard, and no words are cut off, also with large and small text and in a small window.
- **The installed Theseus works as a whole.** A fake bad mod went to Quarantine and its notification came up by itself. Its buttons worked, every page opened with real answers, a switch reached the service, "Run test" caught its own fake mod, a full scan finished, and the tray menu opened and closed the window while Theseus went on.

**What failed on the way:** links had a gray background, some buttons were too narrow for their words, and a narrow window squeezed everything. A dangerous mod's notification stayed away when three others were already there. A message came up when a notification closed while the service was starting again. All fixed. The other failures came from the tests themselves.

**Not tested:**

- The approval window of Windows, and the six buttons that open a file window.
- Whether the mild notifications close after their time, whether they wait during a full-screen game, and the sound.
- The red shield by the clock. The gold one is there, and the red picture exists, but no test looked at it.
- Windows set to 125% or 150%, two screens, and a real screen reader.
- Normal Windows 10 or 11, and real keys. Those are for stage 9.

**Who did what:** Claude wrote the window, the notifications, the tray, the tests that draw and click, and everything the service needed for them. Grok 4.7 wrote `UsageHistory.cs` and its tests. Claude corrected one of those tests. There was no review by another model this time.

**For the next stages:**

- `src/Theseus.Pictures` draws and clicks everything. `scripts/test-window.ps1 -Print` also puts the pictures in the log.
- The window is made in code, without XAML. `Kit/` has the parts, `Pages/` and `Windows/` what's made from them.
- `PartsAnswer.NewTheseus` is ready for updating Theseus itself in stage 8.

## Stage 8: what was proved

Tested on both Windows computers, with the same results on both: 737 of 737 checks, 4,159 of 4,159 in the window, 366 of 366 in the installer's pages, 32 of 32 when installing and removing, 77 of 77 with the installed Theseus, and 34 of 34 when updating and uninstalling. [The test run](https://github.com/SergeantGriff/Theseus/actions/runs/53215612964)

- **Installing:** every copied file is read back and compared, and Theseus has to catch its own harmless fake mod before the install counts as done. Windows' own antivirus gets an exception for Theseus's folder only when it's asked for, and loses it again when Theseus is uninstalled.
- **Updating:** it works while Theseus runs, and Quarantine, backups and settings stay. An older version is refused. When the new version can't start, the old one comes back whole and runs. An update that's cut off halfway is repaired by running the installer again.
- **Theseus updating itself**, with a pretend GitHub: a changed, unfinished, too big or older download is refused, and so is one from another address.
- **Uninstalling:** with everything deleted, nothing stays behind. Quarantine and backups can be kept, as locked as before, and Theseus finds them when it's installed again.
- **Every page was compared with its drawing, side by side**, and the window was used for real: an update, a made-up key that VirusTotal refused, and an uninstall.

**What failed on the way:** the installer asked for the self-test under a wrong name, and the uninstall window crashed when it opened. Both are fixed. The other failures came from the tests themselves.

**Also fixed from stage 7:** two quick changes in Settings could undo each other, the results of a finished scan could disappear, and a file that couldn't be saved or a PC without a browser could crash the window.

**Not tested:**

- A first install in the window from start to finish. It needs a real VirusTotal key, so the test stops at the Keys page. Everything after that page was tested without the window.
- Windows' approval window, which the test computers don't show.
- A real update from GitHub. There's no released version yet.
- Another antivirus than Windows' own.
- Normal Windows 10 or 11, and a restart. Those are for stage 9.

**Who did what:** Claude wrote everything in this stage. Grok 4.7 looked for bugs in the installer's window and reported four, and Qwen4 reviewed the self-update and found one. All were small, and Claude fixed them. Two earlier, bigger review jobs ran out of time, so Claude reviewed stage 7 itself.

**Added afterwards (version 0.8.1):** the setting "Update Theseus", which the owner asked for on January 1, 2027. "Ask me first" is the default. With "Automatic", Theseus installs its own new version while Minecraft is closed and no scan is running, and says so afterwards. Tested on both Windows computers with a pretend GitHub and a pretend Minecraft: 746 of 746 checks, and 4,185 of 4,185 in the window. Everything else above passed again. [The test run](https://github.com/SergeantGriff/Theseus/actions/runs/53233009610)

- By default nothing installs by itself. "Automatic" waits while Minecraft is open, installs once it's closed, and only once.
- When the new version doesn't start, the old one comes back, the user hears it, and that version isn't tried again by itself.
- In this test the installer itself was replaced by a stand-in. What the real one does was tested separately, above.

**For the next stage:**

- `scripts/test-stage8.ps1` builds its own newer and broken versions of the installer.
- `src/Theseus.SetupPictures` draws the installer's pages.
- A release needs a file called `Theseus-Setup-VERSION.exe` and a tag like `v1.0.0`, or Theseus won't find its update.

## For whoever continues

1. Read `docs/BLUEPRINT.md`, `docs/BUILDER-NOTES.md` and `docs/drawings/` first. The blueprint decides how Theseus behaves, the drawings decide how it looks and what it says.
2. Small fixes go in the table at the end of the blueprint. Nothing gets added or redesigned.
3. Push only with `scripts/push.sh`. It searches for anything personal first, and it needs the private word list from the owner's build kit or a new one: the owner's names, and anything else that points to them. That list never goes in this project.
4. Commit times are in UTC (`TZ=UTC`), under a name and email that aren't the owner's.
5. `scripts/build.ps1` builds everything on Windows. `scripts/test-stage1.ps1` installs, opens and removes Theseus, and `scripts/test-stage4.ps1` attacks the installed one. Never run them on a PC you use. `.github/workflows/build.yml` runs everything on every push. The test prints its pictures in the log, and `scripts/pictures_from_log.py` turns them back into files.
6. Without Windows, `Theseus.Core` and `Theseus.Tests` still build and run. If the package site can't be reached, run `dotnet restore src/Theseus.Tests --source EMPTY_FOLDER -p:NuGetAudit=false -p:DisableTransitiveFrameworkReferenceDownloads=true`, then `dotnet build src/Theseus.Tests -c Release --no-restore`. Never put that last setting in `Directory.Build.props`: it stops the window from building.

7. `scripts/build_fakes.py` builds the harmless fake bad mods. `Theseus.Tests --mods FOLDER` compares a private folder of real mods with the tested version, and `--hold FOLDER` holds and releases copies of them. Neither prints their names.

**Not in this project:** the owner's own mods. Stage 9 needs them again. Ask the owner first, copy them from the PC read-only, and add their file names to the private word list.
