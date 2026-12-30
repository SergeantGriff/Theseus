# Builder notes

This tab is for whoever writes the code. The Blueprint tab decides behavior, and nothing here changes a decision made there.

## Source versions

| Project | Commit read | Date |
| --- | --- | --- |
| Rempart | de787ed | 2026-12-27 |
| Minecraft Mod Malware Checker | 65a9871 | 2026-12-28 |
| simplewall | 09c84c2 | 2026-12-24 |
| jNeedle | b8d3ed1 | 2024-01-15 |
| nekodetector | 164630c | 2023-06-08 |
| jSus | 090cbef | 2023-10-16 |
| Minecraft Font | 261ac77 | 2023-02-11 |

The tested prototype, its tests, the research scripts, the marker lists and the drawings are in the build kit, `theseus-build-kit.zip`. Put it in the GitHub project first, because Claude’s workspace doesn’t keep files forever.

## Projects and tools

- Match Rempart: .NET 10 (`net10.0-windows`, x64), WPF for the window, self-contained. The installer targets .NET Framework 4.8, which Windows already has.
- Projects: Theseus.Core, Theseus.Service, Theseus.UI, Theseus.Guard, Theseus.Setup, Theseus.Tests.
- Claude’s workspace has the .NET 10 SDK but can’t reach NuGet, so WPF projects won’t restore there. Core can be built and tested in the workspace. Everything else builds on the GitHub Windows runner.
- Rempart’s comments are in French.

## Where to start in Rempart

| Theseus part | Rempart files |
| --- | --- |
| Service that refuses to stop | SelfDefense/FortressLifetime.cs |
| Self-protection, 10-second guard, repairs | SelfDefense/Citadel.cs, CitadelNative.cs |
| Channel between window and service, caller checks | Ipc/PipeServer.cs, ClientIntegrity.cs, UI Services/ServiceClient.cs |
| Windows approval, 10 minutes | UI Services/ConsentMode.cs |
| Firewall | Network/WfpSession.cs, FirewallGuard.cs |
| Quarantine | Core Services/QuarantineManager.cs, plus the prototype’s Vault.cs |
| Rule trial | Core Engine/RuleHold.cs, Services/RuleGate.cs |
| Independent clues | Core Engine/DecisionCenter.cs |
| Fake library | Core Engine/LibraryIdentity.cs, as the idea only, since it reads Windows libraries |
| Mod DNA | Service Immune/ImmuneSystem.cs, as the idea only |
| Notifications and tray | UI NotificationCenter.cs, NotificationWindow.xaml, TrayIcon.cs, AlertSounds.cs |
| Themes and drawing checks | UI ThemeManager.cs, SnapshotRenderer.cs |
| Installer | Setup/Engine: SetupEngine, Payload, ServiceOps, WindowsIntegration, InstalledProduct |

The guard helper has no Rempart equivalent. It’s new.

## Reading the mod checker’s rating

**Don’t sort by color.** The checker gives “Needs review” the color orange, the same as “Likely malicious”. The prototype treats every orange as serious, which is wrong and has to change.

| Checker result | Theseus treats it as |
| --- | --- |
| red, any label | Serious |
| orange, “Likely malicious” or “Highly suspicious” | Serious |
| orange, “Needs review” | Weak. Held if VirusTotal has never seen the file |
| amber, “Scan incomplete”, or the incomplete marker is set | Couldn’t be read fully. Retry once, then hold |
| amber, anything else | Weak |
| green | Pass |
| A label not in this table | Weak, and written to the log. Add a test that fails when the checker’s labels change |

## The mod opener

**Nothing inside the service ever opens a mod.** The C# rules, the update check, Mod DNA, reading a mod’s ID and reading its language files all open mods too. They run in a second low-rights program with the same limits as the Node box. The prototype reads mod IDs in the main program, so that has to move.

- The prototype’s `host.cjs` loads the checker’s `analyze()` from its web page inside a bare context with no fetch, require or process, and prints one line of JSON.
- Node runs with `--permission`, read access to three files only (host, checker, one copied mod), a 2,048 MB limit, a cleared environment, lowest priority, and a 180-second limit.
- On Windows, add a restricted token at low integrity, a job object (one process, memory cap, ends with the service), and a firewall block.
- The service gives it a private copy named `mod.jar`, never the real path.
- Bundle the newest stable Node with its published SHA-256 checked at build time.
- The checker’s own 367 tests and the prototype’s tests run on every build.

## Websites

| Site | Use | Limits and rules |
| --- | --- | --- |
| VirusTotal v3, `files/{sha256}` | Look up a fingerprint. Never upload | 4 a minute, 500 a day. 404 means never seen. 401 or 403 means a bad key. Count malicious plus suspicious |
| Modrinth v2, `version_file/{hash}` | Is this an official file | No key. Send a proper user agent |
| Modrinth v2, `version_files/update` | Newer versions for this loader and game version | Prefer release versions |
| CurseForge v1, `fingerprints` | Match a file to CurseForge | Needs the key. Murmur2 with seed 1, whitespace bytes removed |
| GitHub releases | New versions of Theseus and borrowed projects | Once a day |

- Weak Modrinth flags: “No record of it” when the file didn’t come from CurseForge either, a mod under 14 days old with fewer than 500 downloads, and a mod ID that belongs to a Modrinth project whose files don’t match.
- Without a CurseForge key, go by the download note Windows attaches (`Zone.Identifier`). If the origin is unknown and there’s no Modrinth record, that’s one weak flag, never more.
- Turn off automatic redirects, allow https only, and only accept the hosts on the built-in list.

## Firewall

Windows filters by program, port and address, not by site name, and these sites change addresses often. So the site list is enforced inside the service, and Windows’ filters do the rest:

- Block all incoming traffic to every Theseus program.
- Allow the service out on TCP 443, plus name lookups. Block everything else.
- Block the window, guard and Node completely, except the local channel.
- Use a dynamic session, so Windows removes the filters if the service stops.
- Look for other programs’ filters aimed at Theseus, the way `WfpSession.cs` finds filters aimed at security programs.

## Saving things safely

- Every saved table is sealed (HMAC-SHA256), written to a new file, flushed, then swapped, keeping the last good copy.
- Quarantine uses AES-256 with a separate seal. The key is protected by Windows for this PC only.
- Stages for quarantine: noted, copied, proved, removed, kept. For holding: noted, moved. For updates and restores, use the same idea.
- Keep the prototype’s named stop points, so tests can cut the power at each one.
- Re-read the fingerprint right before every move, restore or release, so a file swapped at the last moment isn’t trusted.

## Finding Minecraft

- Use process-start events for java.exe and javaw.exe, not a timer. Pause the process first, then decide, then resume or end it.
- Recognize the game by its main class and `--gameDir`. Launchers can hide these in an argument file, so read that too.
- Match the game folder to a scanned mods folder. A game in a folder Theseus doesn’t scan is left alone.
- A crash is an exit code other than 0, a new file in crash-reports, a new hs\_err file, or a saved note that the game was running when the PC went down.

## Drawing to code

| Use | Color |
| --- | --- |
| Background, panels, notifications | #1B1D24, #262932, #343844 |
| Lines, plain buttons | #363A46, #434856 |
| Text: main, normal, quiet | #FFFFFF, #D3D7DE, #A9AEB9 |
| Gold, and text on gold | #FABA28, #1C1508 |
| Red bar and text | #E0483E, #FF8B80 |
| Orange bar and text | #FF9A4D, #FFB877 |
| Green bar and text | #5FD08A, #7FE0A0 |

- Some older drawings use slightly different reds and oranges. Use the ones above everywhere.
- Stepped corners are 4 pixels on buttons and 8 on panels.
- The drawings hold a cut-down font. Ship the full `Minecraft.otf` and `Minecraft-Bold.otf`, with a fallback for letters they don’t have.
- Text has to stay readable at 100% to 200% Windows scaling, and every control has to work from the keyboard.
- A light theme isn’t drawn. Build it from the same layout, and show it to the owner before it counts as done.

## Numbers to match

| Test | Result to reach or beat |
| --- | --- |
| The owner’s 87 mods | 79 pass, 8 weak, 0 quarantined |
| Checker’s own tests | 367 of 367 |
| Crash and power-cut tests | 13 of 13 |
| Update tests | 29 of 29 |
| Update check on 183 real updates | 1 false alarm at most |
| Mod DNA | 143 of 144 matched, 3 wrong of 6,364 at most |
| Idle | About 0.1% processor, 34 MB before the window opens |
