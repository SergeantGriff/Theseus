# Theseus blueprint

Dec 30, 2026 

Theseus Automatic Mod Scanner is a Windows program that scans Minecraft mods for malware and stops the dangerous ones before the game can load them. This blueprint holds every decision about it. **Nothing gets built until the owner says go.**

The drawings are here: [the drawings folder](drawings/).

## CurseForge mods and Modrinth records

“No record of it” on Modrinth only counts as a flag when the mod didn’t come from CurseForge either.

Many CurseForge mods were never on Modrinth, so counting that alone would mark safe mods Suspicious and teach people to ignore the warning. With a CurseForge key, Theseus asks CurseForge directly. Without one, it uses the note Windows attaches to downloads. If that note is missing, the mod gets one weak flag, never more. The other two Scan Methods always scan the mod fully.

The owner agreed to this on December 30, 2026. No decisions are open.

## Where it gets built

Theseus gets built in a public GitHub project from the first day, so people can follow the development. Claude’s workspace can’t make a finished Windows program, but GitHub lends public projects a real Windows computer for free. Every change is built and tested there before it reaches the owner’s PC.

- **Clearly marked as unfinished.** The front page says so, and there’s no download until stage 9 passes.
- **Licenses and credits first.** The GPL v3 license and every credit are there before any borrowed code is.
- **Nothing personal.** No real names, private email addresses, PC details, mod lists, logs or keys. The public copy of this blueprint says “the owner” instead of a name.
- **The owner decides.** Other people can suggest changes, but nothing goes in without the owner’s yes.
- **No real malware.** The test mods are harmless fakes, built from source each time.

Malware makers will be able to read the scanning rules too. That’s true of every open-source scanner, including the ones Theseus is built from, and it’s one more reason to use three Scan Methods instead of one.

## How to use this blueprint

These are the rules for whoever builds Theseus.

1. Read this whole blueprint, the Builder notes tab and every drawing before writing any code.
2. The drawings decide how things look and what they say. This blueprint decides how things behave.
3. Fix small mistakes without asking, and list each one under “Changed along the way”.
4. Ask the owner only when two decisions truly conflict.
5. Don’t add features and don’t redesign anything.
6. Build one stage at a time. A stage has to pass its tests and be saved before the next one starts, so stopping in the middle never leaves a broken program.
7. Install nothing on the owner’s PC, and change nothing there, without a yes from the owner.
8. Never put keys, passwords or codes in chat, in the code or in a log.

## What Theseus is

Theseus is one program that works like an antivirus, but only for Minecraft mods. It runs on Windows 10 and 11 (64-bit), works beside any antivirus, and supports every mod loader, including Fabric, NeoForge, Forge and Quilt.

It scans three things:

- Every .jar file in the mods folders it scans.
- Any .jar in Downloads that is really a Minecraft mod.
- Modpacks (.mrpack and CurseForge .zip packs).

It ignores every other kind of file. “No threats found” on a normal program would be false safety, so Theseus never offers it.

## Rules that never change

**The user is in control.** Theseus asks before changing anything that belongs to the user, except for four actions it takes by itself to protect them:

| Automatic action | How to undo it |
| --- | --- |
| Hold a new mod until it’s scanned | It goes back by itself, or “Use it anyway” |
| Move a dangerous mod to Quarantine | Restore |
| Close Minecraft if a mod in use turns out to be malware | Open Minecraft again |
| Block Minecraft while a new mod is still being scanned | “Play anyway” |

Each one has a setting that turns it off.

**What Theseus never does:**

- It never uploads a mod. VirusTotal, Modrinth and CurseForge only get the file’s fingerprint, which can’t be turned back into the file.
- It never changes what’s inside a mod.
- It never touches worlds.
- It never changes back a file it didn’t rename itself.
- It never lets a passed scan cancel out a flag from another scan.
- It has no accounts, ads or tracking.

**Lowering protection needs Windows approval.** This covers restoring or trusting a mod, using a mod that didn’t finish its scans, trusting a site, turning off a Scan Method, loosening a setting, removing a scanned folder, pausing, uninstalling, and turning off Self-protection or the firewall. One yes lasts 10 minutes. A switch in Settings turns these prompts off.

**Two decisions are locked.** New mods are held by adding “.disabled” to the file name, and admin rights work the way they do in Rempart. Changing either one again means stopping to confirm with the owner first.

## How the program is put together

Theseus has four parts, built the way Rempart is. The part that opens mods has almost no rights, and the part with full rights never opens a mod itself.

*Diagram: Only the background service can change anything (The parts of Theseus and what each one may do)*

Window and tray icon · What you see and click. · Normal rights.\
The sites it needs · VirusTotal, Modrinth, CurseForge · and GitHub. Nothing else.\
Background service · Does all the real work: scans, holds, quarantines, updates and backs up. · Starts with Windows and has full rights. It checks that every request really came from Theseus. · Self-protection and Firewall for Theseus run here.\
Guard helper · Very small. Restarts Theseus · and warns you if it was stopped.\
Mod opener · Reads one mod at a time in a · locked box with no internet.\
Your files · Mods, Downloads, game settings, · Quarantine and backups.\
asks, never does it itself\
fingerprints and update requests\
restart each other\
a copy of one mod\
user rights only

- **Language:** C#, the same as Rempart. The mod checker inside the Theseus scanner stays in JavaScript and runs in its own private copy of Node.js.
- **Rights:** the service drops to the user’s own rights whenever it touches mods, Downloads or game settings. It refuses shortcuts and links that point somewhere else.
- **Restarts:** Windows restarts the service after 5, 10 and 30 seconds if it crashes. The user gets a notification every time that happens.
- **One copy:** opening Theseus twice just shows the window that’s already open.
- **Where things live:** the program is in `C:\Program Files\Theseus`. Quarantine, backups, records and logs are in `C:\ProgramData\Theseus`, which other programs can’t change.
- **Every job is written down first.** Before Theseus moves, swaps or restores a file, it saves what it’s about to do. After a crash, restart or power cut, the job either finishes or leaves everything as it was.
- **Speed:** scans run at the lowest priority and slow down while the PC is busy or a game is open. The tested core used about 0.1% of the processor and 34 MB of memory while idle.

## Scanning

Every mod goes through three Scan Methods by itself. One serious flag from any of them is enough to act, and a pass never cancels a flag.

| Scan Method | What it does | Can it quarantine? |
| --- | --- | --- |
| Theseus scanner | Reads the mod’s code for malware, theft, hidden downloads, fake copies and scrambled code, including mods packed inside mods | Yes |
| VirusTotal | Compares the file’s fingerprint against about 70 antivirus programs | Yes, at the number the user picks |
| Modrinth records | Asks whether this exact file is an official one, and whether the mod is brand new | No, weak flags only |

RatScanner stays a button the user clicks. Theseus never runs it, because the site doesn’t allow that.

### What happens after a scan

| Result | What Theseus does |
| --- | --- |
| All three pass | The mod goes in, with no notification |
| All pass, but VirusTotal has never seen the file | The mod goes in, and a mild notification recommends RatScanner |
| One weak flag | The mod goes in, marked Suspicious, with a mild notification |
| The Theseus scanner says “Needs review”, and VirusTotal has never seen the file | Held until the user chooses |
| Weak flags from two or more Scan Methods | Held until the user chooses |
| One serious flag | Quarantine |
| The file can’t be read, even after one retry | Held until the user chooses |
| VirusTotal is down or the daily limit is used up | Held until it answers. After an hour, a notification offers “Use them for now” |
| The site’s name imitates a real one | Held until the user chooses, even if every scan passes |

- Mods that were there before Theseus are never held. They only get the notification, or Quarantine for a serious flag.
- “Unfamiliar site” is a warning, not a flag. It never adds to the count of Scan Methods.
- Two clues about the same thing count as one clue.
- Trusting a mod covers that exact file and the flags it had that day. A changed file or a new flag gets a fresh decision.
- Every copy of a dangerous mod is quarantined, in the mods folders and in Downloads.

### Strictness

This sets how many VirusTotal engines have to flag a mod before it’s quarantined. Fewer flags than that count as one weak flag.

| Flags needed | Wording in the program |
| --- | --- |
| 1 | Maximum. Quarantines at any single flag, so expect false alarms. |
| 2 | Very strict. Potential for frequent false alarms. |
| 3 | Strict. Potential for occasional false alarms. |
| 4 (default) | Balanced, recommended. Rare false alarms or missed threats. |
| 5 | Relaxed. Potential for occasional missed threats. |
| 6 | Lenient. Potential for frequent missed threats. |
| 7 | Minimal. Fewest false alarms, but highest risk that new threats get through as only a mild flag. |

### When mods get scanned

- **Right away,** as soon as a new or changed mod finishes downloading or copying.
- **Every few minutes, and after sleep,** with a quick look for anything that was missed.
- **Each time Minecraft starts,** by making sure every mod is still the same file that was scanned.
- **Every week,** by asking VirusTotal and Modrinth about each mod again. This goes by time since each mod’s last scan, because the PC isn’t always on. If it’s more than two weeks late, it runs even while playing.
- **Whenever the user asks,** with a full scan, or by picking or dropping a file on the Scan page.

A full scan of 87 mods takes about 25 minutes, because a free VirusTotal key allows 4 requests a minute and 500 a day. Held mods always go to the front of the line.

## New scanning abilities

These came out of reading every scanner Theseus is built from and testing the ideas on real mods. The base scanner is already the strongest one available, so each of these covers something it misses.

### Update check

When a mod gets a new version, Theseus compares what the new one can do with what the old one could do. If the update can suddenly go online or read your clipboard, it’s held and the user sees exactly what’s new.

- It compares 12 abilities: going online, starting programs, loading extra code, using native code, reading the login token, typing commands, reading the screen or keyboard, reading the clipboard, unscrambling hidden data, changing other mods, opening other apps’ folders, and giving server operator rights.
- The mod’s own code and the libraries packed inside it are compared separately.
- Mojang’s official login servers never count as a new ability.
- A new ability alone means hold and explain. It never quarantines a mod.
- Theseus remembers what each version could do, so this also works when the user swaps a file by hand.

In testing, only 1 of 183 real updates gained an ability in its own code, and that one was harmless. When harmful test code was planted in real mods, it showed a new ability 90.9% of the time. It works worst on mods that can already do a lot, like crash helpers and profilers, where it noticed about half.

### Mod DNA

Theseus learns the shape of the code in every quarantined mod, then removes anything that also appears in the user’s clean mods. If a later mod matches 30% or more, that’s a strong clue it’s the same malware under a new name.

It recognized the next version of the same mod 143 out of 144 times, and matched the wrong mod 3 times out of 6,364. A match is a weak flag, not proof. Very small malware doesn’t have enough code to compare, so this doesn’t cover it.

### Rule trial

New or updated scanning rules run on the user’s own clean mods first. If a rule suddenly flags a mod that was fine yesterday, that rule can only warn until it’s been reviewed. This stops a bad update from quarantining half a mods folder.

### More patterns

- 296 known malware markers from jSus and jNeedle, which includes nekodetector’s patterns. The base scanner missed 191 of them, and none appear in the 285 real mods tested.
- Three new rules: browser folders on Linux, Mac and old Edge, searches for saved passwords inside browser databases, and FileZilla logins.
- A fake library check, for a packed library that uses a well-known name but isn’t the real file.
- An imposter check, for a mod that says it’s a Modrinth mod but isn’t one of its official files. Alone, this is a weak flag, because edited and home-made mods trip it too.

## Holding mods, blocking and closing Minecraft

### Hold new mods

A held mod stays in the mods folder with “.disabled” added to its name, so no mod loader can load it. When it passes, Theseus takes the ending off again.

- **Settings:** Off, Until scanned, or Until all scans finish (default). “Until scanned” waits for the Theseus scanner and Modrinth, but not VirusTotal.
- Mods in Downloads are scanned but not renamed, because Minecraft can’t load them from there.
- If the user already has a disabled file with the same name, Theseus picks a different name and never overwrites theirs.
- If a launcher puts a held mod back, Theseus removes the extra copy and keeps holding the first one.

### Block Minecraft during a scan

If Minecraft starts while a new mod in that game folder is still being scanned, Theseus stops it before any mod loads. The notification shows the time left.

1. **“Minecraft was stopped”** shows the time left and one button, “Play anyway”. Doing nothing means waiting.
2. **“Play anyway”** unfolds the second warning, “Play without the scan?”, with three choices: “Play with this mod”, “Play without this mod”, and “Wait for the scan” in gold.
3. **“Play without this mod”** leaves the new mod held and lets Minecraft start. If another mod needs it, Theseus says so first.
4. **“Use my old version”** replaces “Play without this mod” when the new mod is an update and Theseus has the old version saved.

This is on by default. During later full scans the user can keep playing. The first scan after installing is the exception, and it says to wait.

### Close Minecraft

If a mod that’s already running turns out to be malware, Theseus closes the game. It asks Minecraft to close normally so the world saves, then forces it closed after 20 seconds.

- **Settings:** Ask me first, 3 flags, 5 flags (default), or 7 flags. The number can never be lower than the one that quarantines.
- An exact match with known malware always counts, whatever the number is.
- If only the Theseus scanner calls a running mod dangerous, Theseus asks before it closes the game.
- Windows won’t let anyone move a mod while the game is using it. Until Minecraft closes, the notification says the mod will be secured when it does, with a button to close the game now.
- If a dangerous mod already ran, the notification lists what to do: close Minecraft, run a full scan with your own virus protection, sign out of your accounts everywhere, and change your passwords, email first.

## Quarantine

A quarantined mod is encrypted, so it can’t run and other antivirus programs don’t react to it.

1. Write down what’s about to happen.
2. Make the encrypted copy, open it again, and check that it matches the original.
3. Only then remove the original.

If the PC loses power at any point, the mod ends up either fully in Quarantine or still in place and scanned again. This passed every simulated power cut.

**When a dangerous mod is found**

| Choice | What happens |
| --- | --- |
| Automatic (default) | Secures it, then tells the user |
| Ask me first | Holds it so it can’t load, and waits for an answer |
| Just tell me | Leaves it in place and warns the user. Needs Windows approval to turn on |

**Rules**

- Mods stay in Quarantine until the user restores or deletes them.
- Restore shows why the mod was flagged and links to its VirusTotal results and RatScanner. Restoring trusts that exact file only.
- Delete asks once and can’t be undone.
- If another mod needs the quarantined one, Theseus says so and suggests a safe copy from Modrinth.
- Quarantined mods are included in the weekly scan. If the flags disappear, Theseus tells the user, but it never restores a mod by itself.
- When several mods are caught at once, they share one notification.

## Mod updates

One click updates a Modrinth mod, and nothing changes until the new version passes every scan. For CurseForge mods, “Update” opens the mod’s page instead.

1. Download the new version from Modrinth to a private folder.
2. Check its size, its fingerprint, its name and its mod ID.
3. Scan it with all three Scan Methods, and run the update check for new abilities.
4. Save the old version and its settings.
5. Wait for Minecraft to close, then swap them.

If any step fails, the old version stays. The test version of this passed all 29 checks, including being stopped at 9 different points. It hasn’t been tested with a real Modrinth download or on Windows yet.

**Auto update**

| Choice | What happens |
| --- | --- |
| Off | Theseus only shows which mods have updates |
| Ask me first (default) | Shows each update, then installs it while Minecraft is closed |
| Automatic | Installs an update by itself, but only when every scan is clean |

- **Wait before updating:** 3 days by default, so other people find a bad update first. The Update button works right away.
- **Finished versions only.** Theseus skips betas and early versions.
- **It has to match** the user’s Minecraft version and mod loader.
- **Mods that need each other update together.** “Ask me first” shows both. “Automatic” updates both, or neither if one fails.
- **Going back:** Theseus keeps one old version of each mod, with its settings. “Go back to the last version” is on the mod itself.

## Backups and crash help

Backups are for game settings only, in case a crash corrupts them or resets them to the defaults. They never include worlds, and they have nothing to do with virus scanning, so nothing on this page is ever called “clean”.

**What gets saved:** Minecraft’s options (controls, video and sound), every mod’s settings, shader settings, and the server list.

- Theseus saves a copy each time Minecraft closes normally, and whenever the user clicks “Back up now”.
- It keeps the last 5 copies. Each one says how many settings are different from now.
- Restoring needs Minecraft closed. Theseus saves the current settings first, so a restore can be undone.

**After a crash,** Theseus compares the settings with the last saved copy. If any changed, the “Your settings changed” notification shows which ones, with “Put my settings back” in gold. The setting for this is Off, Ask me first (default), or Automatic.

**Settings are shown in plain English.** The names come from each mod’s own language file, so “rainVolume” shows as “Rain sound volume”. When Theseus isn’t sure of a match, it shows a tidied version of the raw name instead of guessing. In the 87 mods tested, 46 had readable names.

**Crash pack.** One button puts the crash report, the logs and the changed settings in one file for an AI chatbot. The user’s name, logins and server addresses are left out.

## Protecting Theseus itself

Malware often turns off security programs before it does anything else, so Theseus has two protections of its own. Both are on by default, and turning either one off takes a second window and Windows approval.

### Self-protection

- Every 10 seconds, Theseus makes sure its startup, files and settings are the way it left them, and repairs anything that changed.
- It refuses requests from other programs to stop it, change it or delete it.
- The window, the service and the guard helper only listen to each other. Each one checks that the other is the real Theseus program.
- If the service is stopped anyway, the guard helper starts it again and shows “Theseus was turned off”, with the time, how long it was off, and which program did it when Windows can say.
- That notification never appears for a normal restart, a Theseus update or the user’s own pause.
- If the tray icon is killed, the service brings it back.
- Theseus steps aside in Windows safe mode, so the PC can always be repaired.

### Firewall for Theseus

This protects Theseus and nothing else. It doesn’t protect the PC, and it doesn’t affect any other program.

- Nothing can connect in to Theseus from the network.
- Only the background service can go online, and only to VirusTotal, Modrinth, CurseForge and GitHub.
- The window, the guard helper and the mod opener have no internet at all.
- If another program cuts off Theseus’s internet, the user gets a warning.
- The rules disappear if the service stops, so they can never leave the PC without internet.

### The honest limit

Malware that already has full administrator rights can eventually stop any program, including Theseus. These protections make that slower, louder and harder to hide. They don’t make it impossible.

## Every page

The menu has eight pages in three groups under the Dashboard. The [drawings](drawings/) show the exact look and wording of each one.

| Group | Page | What it’s for |
| --- | --- | --- |
|  | Dashboard | Shows if you’re protected, what needs attention, and the main switches |
| Security | Scan | Full scan, scan one file, scanned folders, weekly scan |
| Security | Protection | Scan Methods, strictness, what Theseus does, protecting Theseus, trusted sites, the test |
| Your game | Mods | Every mod and its results, updates, held mods and Quarantine |
| Your game | Backups | Saved copies of game settings, and the crash pack |
| Your game | History | A record of scans and actions |
| Theseus | Performance | What Theseus uses on the PC |
| Theseus | Settings | Appearance, notifications, general options, logs, Built from |

### Rules for the pages

- **Dashboard:** the headline says “You’re protected” whenever everything is working, even if a mod is waiting for a choice. Those mods show under “Needs attention”. It turns orange while protection is paused or a Scan Method isn’t working, and red when a dangerous mod ran. Each switch does the same thing as its setting, and turning Quarantine off means “Just tell me”.
- **Scan:** a mod, folder or modpack can be dropped anywhere on the page. A running scan can be paused or stopped, and shows results as it goes. Scanning one file shows its result right on the page, including “No threats found”.
- **Protection:** “Run test” uses a harmless fake mod and shows each step. “Back to recommended” shows what will change first.
- **Mods:** two tabs, Installed and Quarantine. Held mods sit at the top because they need a choice. The red number on the menu is how many mods are in Quarantine.
- **Backups:** game settings only.
- **History:** a record, nothing else. It keeps 90 days. Its buttons open the mod on the Mods page, where the choices are.
- **Performance:** “Adjust by itself” slows Theseus down while the PC is busy. The graphs mark what caused each rise.
- **Settings:** “Built from and licenses” is a small line at the bottom that opens its own page.

### The tray icon

The shield stays by the clock the whole time Theseus is running, and turns red when something needs attention. Right-clicking it shows the status, Open Theseus, Scan now, Quarantine with its number, Report a problem, and Close window. Closing the window never stops Theseus.

## Every notification and small window

Notifications appear at the bottom right, and each one opens up with “Details”. The gold button is always the recommended choice.

### Rules

- One mod gets one notification, which updates instead of stacking up. No more than three show at once.
- Red ones, and any that need a choice, stay until the user closes them. Mild ones close after 45 seconds.
- The timer stops while the mouse is on a notification, and nothing on it moves or changes.
- Mild ones wait until the user leaves a full-screen game.
- Clean mods never cause a notification, unless the user asked for that scan.
- Only a quarantine makes a sound.

### Notifications that are drawn

| Notification | When it appears | Color | Gold button |
| --- | --- | --- | --- |
| Dangerous mod blocked | A dangerous mod was quarantined before it ran | Red | Close |
| Dangerous mod found | A dangerous mod already ran | Red | Close |
| Suspicious mod found | One Scan Method flagged a mod | Orange | Close |
| Suspicious mod found | Two or more Scan Methods flagged a mod | Orange | Keep it out |
| Couldn’t scan a mod | The file can’t be read | Orange | Keep it out |
| VirusTotal isn’t responding | It’s been down for over an hour and mods are held | Orange | Keep waiting |
| Unfamiliar site | The mod came from a site that isn’t trusted | Orange | Close |
| Possible fake site | The site’s name imitates a real one | Red | Delete the mod |
| Minecraft was stopped | Minecraft started while a new mod was being scanned | Gold | None. The only button is “Play anyway” |
| Mod updates available | Mods have newer versions | Gold | View updates |
| Update has a new ability | The update check found something new | Orange | Keep the old version |
| Your settings changed | Settings are different after a crash | Gold | Put my settings back |
| Theseus was turned off | Another program stopped it | Red | Close |

### Notifications that use the same design

These aren’t drawn separately. They reuse the design above with this wording.

| Notification | Wording |
| --- | --- |
| New to VirusTotal | “No antivirus program has seen this file yet. The other scans found nothing. For a second opinion, scan it on RatScanner.” |
| Ready to play | “The scan finished. You can start Minecraft now.” Only shows after Minecraft was stopped for a scan. |
| Theseus restarted | “Theseus crashed and started again. Your mods are still protected.” With “Report a problem”. |
| Key stopped working | “VirusTotal didn’t accept your key. New mods stay held until this is fixed.” With “Open Settings”. |
| Internet cut off | “Something is blocking Theseus from the internet, so it can’t finish its scans.” Names the program when Windows can say. |
| No longer flagged | “The programs that flagged Example Mod no longer do. It’s still in Quarantine. You can restore it if you trust it.” |
| Theseus updates | “2 parts of Theseus have updates.” With “Later” for 1, 3 or 7 days. |
| Theseus is updated | “Theseus installed version 1.2.0 by itself. Your settings, Quarantine and backups are still there.” Only when “Update Theseus” is Automatic. |

### Small windows

| Window | Opens from |
| --- | --- |
| Restore a mod | Quarantine |
| Trusted sites | Protection |
| Turn off Firewall for Theseus | Protection |
| Turn off Self-protection | Protection. Same window, saying “Other programs will be able to change Theseus or turn it off.” |
| Pause protection: 10 minutes, 1 hour, or until restart | Protection |
| Play without the scan? | “Play anyway” |
| Report a problem | Dashboard, tray menu and Performance |
| Uninstall Theseus | Windows Settings |

## Every setting and its default

The defaults protect the user without any setup. “Yes” in the last column means making it looser needs Windows approval.

| Page | Setting | Choices | Default | Approval |
| --- | --- | --- | --- | --- |
| Protection | Theseus scanner, VirusTotal, Modrinth records | On, Off | On | Yes |
| Protection | Strictness | 1 to 7 | 4 | Yes |
| Protection | Hold new mods | Off, Until scanned, Until all scans finish | Until all scans finish | Yes |
| Protection | Block Minecraft during a scan | On, Off | On | Yes |
| Protection | Close Minecraft | Ask me first, 3, 5 or 7 flags | 5 flags | Yes |
| Protection | Self-protection | On, Off | On | Yes |
| Protection | Firewall for Theseus | On, Off | On | Yes |
| Protection | Trusted sites | Add, Remove | Modrinth, CurseForge | Yes, to add |
| Scan | Scanned folders | Add, Remove | Minecraft’s mods folder, Downloads | Yes, to remove |
| Scan | Find modpacks from other apps | Off, Ask me about each, Scan all | Off | No |
| Scan | Re-check all mods | Off, Every day, Every week, Every month | Every week | Yes, to turn off |
| Mods | When a dangerous mod is found | Automatic, Ask me first, Just tell me | Automatic | Yes |
| Mods | Auto update | Off, Ask me first, Automatic | Ask me first | No |
| Mods | Wait before updating | No wait, 1, 3, 7 or 14 days | 3 days | No |
| Mods | Keep old mod versions | On, Off | On | No |
| Backups | Back up automatically | On, Off | On | No |
| Backups | If your settings changed | Off, Ask me first, Automatic | Ask me first | No |
| Performance | Adjust by itself | On, Off | On | No |
| Performance | Save usage history | On, Off | On | No |
| Settings | Theme | Light, Dark | Dark | No |
| Settings | Color | Any color, for buttons and switches | Gold | No |
| Settings | Text size | Small, Normal, Large | Normal | No |
| Settings | Main text, Counts and warnings | Built-in or an imported font | Built-in | No |
| Settings | Mild notifications timer | 15, 30, 45 or 60 seconds, or until closed | 45 seconds | No |
| Settings | Sound | On, Off | On | No |
| Settings | Mod updates notification | On, Off | On | No |
| Settings | Theseus updates notification | On, Off | On | No |
| Settings | Start with Windows | On, Off | On | Yes |
| Settings | Update Theseus | Ask me first, Automatic | Ask me first | No |
| Settings | Ask before lowering protection | On, Off | On | Yes |
| Settings | VirusTotal key | Change | Set in the installer | No |
| Settings | CurseForge key | Add, Change, Remove | Not added | No |
| Settings | Keep logs | On, Off | On | No |

- Red, orange and green always keep their meaning, whatever color the user picks for buttons.
- Turning a setting off explains what the user loses, in one sentence.
- If the settings file is ever damaged, Theseus uses its saved copy. If that’s damaged too, it goes back to these defaults and says so.

## Installing, updating and uninstalling

### Installing

1. **Welcome.** Says what Theseus does and that a free VirusTotal account is needed.
2. **License.** GNU General Public License, version 3.
3. **Keys.** The VirusTotal key is required, and “Next” stays off until the key works. “Get a free key” opens the page and the steps. The CurseForge key is optional.
4. **Options.** Start with Windows, hold new mods, desktop shortcut, and which folders to scan.
5. **Antivirus exception.** Recommended, not required. Theseus can add it to Windows’ own antivirus. For any other antivirus, it shows the folder to add by hand.
6. **Installing.** Copies the files, checks every file against a built-in list of fingerprints, sets up protection, starts Theseus, and tests it with a harmless fake mod.
7. **Finish.** Offers to scan every mod now and recommends waiting to play until that finishes.

If anything fails, the installer puts the PC back the way it was. It also refuses to start if its own files are damaged.

### Updating

- **Theseus itself:** once a day it asks GitHub whether there’s a newer version. It verifies the download’s fingerprint before installing and keeps every setting, backup and quarantined mod. If the new version won’t start, the old one comes back.
- **Who starts it:** “Update Theseus” in Settings. With “Ask me first”, the user presses the button on the Built from page. With “Automatic”, Theseus does it while Minecraft is closed and no scan is running, and says so afterwards. A version that didn’t start on this PC is only tried again when the user asks.
- **Borrowed code:** the same daily look checks every project Theseus is built from. Those updates never install by themselves. “Save update details” makes a file the owner can bring to Claude, and the changes get reviewed, tested and added to the next version.
- **A new Node.js** also waits for approval.

### Uninstalling

The window asks what to do with the things Theseus was holding.

| Item | Default | Other choice |
| --- | --- | --- |
| Mods in Quarantine | Delete | Keep secured, in case Theseus is installed again |
| Held mods | Leave them off | Delete |
| Game settings backups | Keep | Delete |

- There’s no way to restore quarantined mods from this window. That has to happen before uninstalling.
- Theseus removes everything it added to Windows, including its startup entry, firewall rules, saved keys, and the antivirus exception if it added one. If the user added an exception by hand, the last screen reminds them to remove it.
- Other mods, worlds and current game settings stay exactly as they are.

## Look and wording

Theseus is Minecraft-themed but modern: flat, dark, stepped pixel corners and blocky text. It should feel as up to date as Rempart, not like an old Windows program.

- **Gold** is the main button, the current page and the switches.
- **Red** means dangerous, **orange** means a choice is needed, and **green** means fine.
- **The hero with the shield** is the logo in the menu and the installer, big enough to see the details.
- **The shield alone** is for notifications, small windows, the tray, the program icon and the big Dashboard picture.
- **Bold numbers** only where the number matters.

### Wording rules

- Say what happened and why, in as few words as that takes.
- Say “scan”, not “watch” or “check”. Say “Scan Methods”. Say “secured”, not “locked”.
- “Malware” is the thing. “Dangerous”, “Suspicious” and “Clean” are the ratings.
- Use real folder paths.
- Use general names in the program: “your virus protection”, “your regular firewall”, “an AI chatbot”. Brand names only belong in Built from, licenses and updates.
- Links say “View VirusTotal results” and “Scan on RatScanner”.
- For parts of the window, use Rempart’s names.

## Borrowed code and licenses

Theseus is released under the GNU General Public License, version 3, because Rempart and simplewall require it. Every project gets full credit on the Built from page, in the installer and in the source code.

| Project | What Theseus uses it for | License |
| --- | --- | --- |
| [Rempart](https://github.com/Mitras310/Rempart) | The base: service, windows, installer, self-protection, firewall | GPL v3 |
| Minecraft Mod Malware Checker, by Eyad | The base of the Theseus scanner | MIT |
| jNeedle, by KosmX | Known malware patterns | MIT |
| nekodetector, by MCRcortex | Known malware patterns, included through jNeedle | MIT |
| jSus, by Ned Loynd | What malware tries to steal | 0BSD |
| simplewall | Small parts of the firewall and update notices | GPL v3 |
| Node.js | Runs the mod checker | MIT |
| [Minecraft Font](https://github.com/IdreesInc/Minecraft-Font), by Idrees Hassan | The text in Theseus | Open Font License |

MCAntiMalware was tested and left out. It’s made for server plugins, and its rules would call normal mods malware.

## Build stages

The build has nine stages. Each one ends with something that works, so running out of usage only pauses it.

| Stage | What gets built | It’s done when |
| --- | --- | --- |
| 1. Workshop | The public GitHub project, the borrowed code, and a plain test window | The Windows test computer builds, installs, opens and removes the test window |
| 2. Scanner | The three Scan Methods, the extra patterns, and how a mod is judged | It gives the same results as the tested version on all 87 mods and catches every fake bad mod |
| 3. Holding and Quarantine | Hold, release, quarantine, restore, block, close | Every simulated crash and power cut ends safely |
| 4. Service and protection | The background service, guard helper, Self-protection, firewall | Another program can’t stop it, change it or cut it off without a warning |
| 5. New abilities | Update check, Mod DNA, rule trial | It matches the numbers from testing |
| 6. Updates and backups | Mod updates, old versions, game settings, crash pack | All 29 update checks pass on Windows, and settings restore exactly |
| 7. Pages and notifications | Every page, notification, small window and the tray | Each one is compared side by side with its drawing |
| 8. Installer | Install, update, repair, uninstall | It installs and uninstalls on the test computer and leaves nothing behind |
| 9. Full test | Everything together | Every earlier test passes again, and a separate reviewer finds no serious problem |

After stage 9, Theseus goes on the owner’s PC with full protection on from the first day. The logs from real use then decide what version 1.1 fixes.

**Effort:** Max for the whole build. It’s best to start right after usage resets.

**Cost:** nothing. GitHub’s standard Windows computers are [free for public projects](https://docs.github.com/billing/managing-billing-for-your-products/managing-billing-for-github-actions).

## Tests on a real PC

This list is kept out of the public project, because it describes one person's PC.

## Gaps filled while writing this

The owner went through each of these on December 30, 2026 and agreed to them.

- **After Minecraft was stopped for a scan,** a notification says when Minecraft can be started. Theseus can’t press Play in the launcher itself.
- **During the first scan,** starting Minecraft shows the same “Minecraft was stopped” notification, with “Play anyway”.
- **When Theseus closes Minecraft,** it asks the game to close normally and forces it after 20 seconds.
- **When only the Theseus scanner calls a running mod dangerous,** it asks before closing the game.
- **Dropping a file that isn’t a mod on the Scan page** says “This isn’t a Minecraft mod, so Theseus didn’t scan it.”
- **Theseus restarting after its own crash** has an orange notification, worded in the notifications section. It only says the mods are still protected after Theseus has made sure nothing changed while it was down.

## What Theseus can’t do

- No scanner catches everything. Brand new, well-hidden malware can still get through.
- It scans mods, not the whole PC. A regular antivirus is still needed.
- Malware with full administrator rights can eventually stop it.
- Where a file came from is sometimes unknown, because some apps and unzipping erase that information.
- Until Theseus is code signed, Windows may warn people when they run the installer.

## Later, not in version 1

- Rewriting the mod checker in C#, running the old and new versions side by side until they agree.
- The first public download: code signing, and the installer’s fingerprint posted on GitHub beside it.
- Looking for malware split across several mods. It gave too many false alarms in testing.

## Changed along the way

This is the record of decisions that replaced earlier ones, so nobody brings the old version back.

| Earlier | Now |
| --- | --- |
| Never rename mods | Hold new mods with “.disabled” |
| No firewall of its own | Firewall for Theseus, which protects only Theseus |
| VirusTotal quarantines at 3 flags | 4 flags |
| Clean and flagged mods called “Worth a look” | Clean, Suspicious, Dangerous |
| Separate pages for Quarantine and mod backups | Both live on the Mods page. Backups is game settings only |
| Tray menu could close the icon | The icon always stays while Theseus runs |
| Practice mode before real protection | Full protection from day one, then improve from the logs |
| Scan files from the Windows right-click menu | Removed. Everything happens inside Theseus, on the Scan page |

The builder adds small fixes to this table as they happen.

**Small fixes made while building**

| Stage | What was wrong | Fix |
| --- | --- | --- |
| 1 | The build kit lists `ioc/list.json` as 296 malware markers. It held 921, because it still had 625 from MCAntiMalware, which this blueprint leaves out. | Only the 296 agreed markers are in this project, in `reference/research/markers.json`. |
| 1 | The build kit's folder for the fake bad mods had no source files in it. | New harmless fakes get written in stage 2. |
| 1 | The builder notes place `RuleGate.cs` with Rempart's service. | It's in `Rempart.Core/Services`. |
| 1 | Rempart leaves its own uninstaller behind until the PC restarts. | Theseus removes its uninstaller as soon as it finishes. |
| 2 | The blueprint doesn't say how much each of the 296 markers counts. Some are a malware server's own name, and others are as vague as `C:\Users\`. | 70 known malware names and servers are serious. 154 things that thieves look for need review. 72 vague ones are a mild flag. `reference/research/make_markers.py` lists them. |
| 2 | The builder notes' rating table misses three things the checker can say: "No known indicators" (green), and "Suspicious" or "Worth a look" in orange. | Green passes. The two orange ones count as "Needs review", so they're weak. |
| 2 | The three new rules have no weight written down. | Each weighs the same as the checker's own rule for Chrome on Windows: saved logins are serious, the folder alone needs review. |
| 2 | The 180-second scan limit went by the clock. At the lowest priority, a game could stretch a normal scan past it, and a good mod would be held. | The 180 seconds are processor time now, with 15 minutes as the end of it. |
| 2 | "Trusting a mod" didn't say what happens when a trusted flag gets milder. | Only a new flag, a more serious one, or more VirusTotal engines count as new. |
| 3 | It isn't said what happens to a link in the mods folder that points to another file. | It's held like a file that can't be read. Theseus never follows it, and never touches what it points to. |
| 3 | "Every .jar file in the mods folders" doesn't say whether folders inside them count. Some loaders load those too. | They count, except hidden ones and the one where Forge unpacks mods, because the game writes those itself while it runs. |
| 3 | A mods folder can be added later, with mods already in it. | Those count as "there before Theseus", so they aren't held. |
| 3 | A mod that's already in can get weak flags from two methods later on. | That's a notification. Only a serious flag takes a mod out again. |
| 3 | "Just tell me" leaves a dangerous mod in place, but a new one is already held at that moment. | It stays held until the user chooses. A mod that the user keeps this way never closes Minecraft by itself. |
| 3 | "An exact match with known malware" wasn't defined. | The mod checker's rules for one known kind of malware, and the 70 markers with malware's own names and servers. |
| 3 | A newer file can come in under the name of a mod that's still held. | The newest one gets the name back. The older one stays disabled. |
| 3 | Theseus can't have seen whether a mod ran before it was installed, or while it was off. | It compares the mod's date with Minecraft's own log. |
| 3 | A saved table that was repaired from its copy could lose that copy at the next save. | It's repaired right away. |
| 4 | There's no notification for "another program changed Theseus, and Theseus put it back". | It shares the wording style of "Theseus was turned off": "Something changed Theseus", with what was changed. The other new one says that damaged settings went back to the defaults. Stage 7 draws them. |
| 4 | Theseus can only repair a changed program file if it has a good one. | It keeps a spare copy of its own program files with its records. |
| 4 | A rule about Node could hit the copy of Node that the user installed. | Theseus's own copy is called `Theseus.Node.exe`. |
| 4 | The background service has full rights, so it couldn't use the user's rights to start the programs that open mods. | They run as Windows' own low account, Local Service, in the same locked box. |
| 4 | The blueprint doesn't say what happens when Theseus stops for an update and the update never comes. | Windows starts the guard helper again after 10 minutes. It starts Theseus and tells the user. |
| 4 | A program can also freeze Theseus instead of stopping it. | The service tells the guard helper every 10 seconds that it's still moving. After 2 minutes without that, the guard helper ends it and starts it again. |
| 4 | A program can cut Theseus off without a firewall rule, with Windows' own list of addresses (the hosts file). | Theseus looks there too. |
| 4 | "Which other programs can't change" didn't say whether administrators may read the records. | They can read them and not change them. Normal programs can't even read them. |
| 4 | If the settings file is damaged, an older copy could protect less than the last settings. | Both copies are always the same. When both are damaged, Theseus goes back to the defaults, which protect, and says so. |
| 4 | A program that keeps changing the same Theseus file would make them fight forever. | Theseus puts a file back 5 times at most until its next start. |
| 4 | Without a VirusTotal key, new mods stay held, and there's no way to enter one before stage 7. | That's right for the finished program, because the installer asks for the key first. Until then the tests switch VirusTotal off. |
| 5 | Which earlier version does an update get compared with? | With every version of it that the user had and that wasn't quarantined. So going back to an older version, or swapping by hand, never raises an ability that was already accepted. |
| 5 | A library packed inside an update can bring a new ability, but the research counted libraries apart. | A library counts when none of the user's other mods has exactly the same one. Otherwise nothing is new. |
| 5 | The research found two abilities it missed: giving operator rights, and changing a mod through Java's other way to open a .jar. | Both are in. |
| 5 | Mojang's login servers never count, but code that names one could still go online elsewhere. | Only code that names nothing but Mojang's login servers is left out. |
| 5 | The user can get an update before all its scans are done, and a new ability is known early. | It's held as soon as it's known, like a mod from a fake site. "Use it anyway" and "Keep it out" are the answers, called "Update anyway" and "Keep" in the drawing. |
| 5 | Mod DNA was tested on a mod's own code. Malware can hide in a mod packed inside an empty one. | A mod with almost no code of its own is known by what's inside it. |
| 5 | "Until it's been reviewed" didn't say how a rule trial ends. | The user decides about each mod that the rule flagged: use it anyway, or Quarantine. When none is left, or the next version of the rules is right again, the rule counts fully. |
| 5 | The scanning rules come with a new version of Theseus, so the trial needs a start. | Theseus notices that its scanning files changed, and reads the user's mods with the new rules before any new mod. |
| 6 | Fabric API is needed by nearly every mod, so one bad update would stop all of them. | A mod that more than 5 others need gets updated by itself first. The ones that need it only follow when that worked. |
| 6 | "Passes every scan" would stop every update of a mod that already has a weak flag. | When the user clicks Update, a weak flag that the old version has too doesn't stop it. Anything new does. "Automatic" still needs every scan to be clean. |
| 6 | VirusTotal has often never seen a new version. | That isn't clean enough for "Automatic", so Theseus asks instead. |
| 6 | The blueprint doesn't say how Theseus knows the Minecraft version and the loader. | From the game's own log. If most mods don't agree with that, the mods themselves say it. If that isn't clear either, Theseus doesn't offer updates, because a wrong one could break the game. |
| 6 | An author can mark a version as finished on Modrinth and still call it a beta. | What's marked on Modrinth counts. |
| 6 | An update can need a mod that isn't there, or leave out something that another mod needs. | It's stopped, and Theseus says which mod it is. |
| 6 | After going back, "Automatic" would install the same update again the next day. | That version never comes by itself again. The Update button still works. |
| 6 | "Use my old version" didn't say what happens to the new one. | It stays in the folder, disabled, and Theseus stops asking about it. |
| 6 | The blueprint doesn't say how often Theseus looks for mod updates. | Once a day, and whenever the user asks. |
| 6 | "Settings restore exactly" didn't say what happens to settings files that came later. | Every saved file comes back byte for byte. Files that came later stay, because they can belong to a new mod. |
| 6 | Minecraft also changes some of its options by itself, such as the last server. | Those don't count as changed settings. |
| 6 | "Theseus closed normally" and "crashed" have a case in between: Theseus had to force Minecraft to close. | That counts as a crash, because the game couldn't save. |
| 6 | Some settings files only make sense to their own mod. | Each one counts as one change. |
| 7 | The red number next to Mods is only drawn on the Mods pages. | It's on every page while something is in Quarantine, so it isn't missed. |
| 7 | The drawings show "Update" in the list of mods, and "Update to 2.5.0" next to it. | Both start the update. Clicking the rest of the row only shows the mod. |
| 7 | The blueprint says folders can be added, but no drawing shows how to remove one. | Each scanned folder has a Remove button next to Scan. |
| 7 | "Old mod versions" can only be switched on the Dashboard. | The same switch is under Auto update on the Mods page too. |
| 7 | The color chooser, the two key windows, "Back to recommended", "How to read this page", the license window and "are you sure" aren't drawn. | They use the same look as the drawn small windows. |
| 7 | Ten notifications are in the table but not drawn: dangerous mod found, New to VirusTotal, Ready to play, Theseus restarted, Key stopped working, Internet cut off, No longer flagged, Theseus updates, settings reset, and something changed Theseus. | They use the same look, with the words from the table. |
| 7 | "Three at most" didn't say what happens when a dangerous mod is the fourth. | A more serious one takes the place of a less serious one, which comes back later. On a small screen, the less serious ones wait until there's room. |
| 7 | Small windows aren't drawn. | When the window gets narrower than the drawing allows, everything in it gets smaller, so nothing is squeezed or cut off. |
| 7 | The drawn tray icon for "needs attention" comes from an older shield. | It's today's shield in red. |
| 7 | A light theme isn't drawn. | It has the same layout with light colors. It counts as done when the owner has seen it. |
| 7 | The drawings space the letters a little wider. | Left out. Windows can't do that by itself, and the difference is 1 or 2 points on a line. |
| 8 | The installer's pages are only drawn for a first install. | With Theseus already installed, they're Welcome, Install and Finish, and offer to update or repair it. Everything the user chose stays. An older version is refused. |
| 8 | The Antivirus page is only drawn for Windows' own antivirus. | With another antivirus it names it, copies the folder's name, and has "I added it". |
| 8 | The blueprint says that a failed install is undone, but not what the user sees. | "That didn't work", with the file that says why. After Cancel it's "Nothing was installed". |
| 8 | The steps to a key aren't drawn. | "Get a free key" shows them in a small window, with a button for the page. |
| 8 | What's kept after uninstalling has no place in the blueprint. | It stays in Theseus's data folder, as locked as before, with the key that opens it. Theseus finds it there when it's installed again. The last screen says so. |
| 8 | Updating Theseus itself has no button in the drawings. | "Update Theseus" is on the Built from page, next to the line about the new version. |
| 8 | The blueprint didn't say who starts an update of Theseus. | The owner chose a setting for it on January 1, 2027: "Ask me first" or "Automatic". |
| 8 | The fingerprint for an update has to come from somewhere. | It's the one that GitHub works out for each file. That catches a damaged or swapped download, but not someone who takes over the GitHub account. Only code signing does, which comes with the first public download. |
| 9 | A .jar can be built with two lists of files: a harmless one for a scanner and another one for Java. | Theseus reads the list the way Java does. A file that can be read in more than one way, lies about a size, or hides a mod in a picture or behind a folder's name counts as one that can't be scanned, so it's held. |
| 9 | Code can be written in an old way that Java reads and the mod checker doesn't, or be so big that the mod checker only looks at a part of it. | Both are held. None of the 46,694 pieces of code in the 94 test mods is like that. |
| 9 | The blueprint says that nothing is scanned while protection is paused, but not what happens to a game that starts then. | It isn't stopped. Theseus only remembers that it runs, and with which mods, so it never says later that such a mod didn't run. |
| 9 | A new mod that another program keeps closed can't be held. | Minecraft doesn't start with it until it can be read, or until "Play anyway". The notification says that another program is using it. |
| 9 | "0 of 0 engines" at VirusTotal looked like a pass. | It counts as a file that VirusTotal has never seen. |
| 9 | After a second crash, "Put my settings back" could bring back the broken settings. | They're compared with the copy that was last saved normally or put back. |
| 9 | A restore that can't be finished was tried again every 10 seconds. | Everything goes back to how it was before the restore, and the user hears that it didn't work. |
| 9 | The blueprint doesn't say what other Windows users of the same PC see. | Theseus works for one user. The window tells the others so, and closes. Administrators can still install, update and remove it. |
| 9 | When another program keeps the scanner from starting, mods just stayed held. | The Dashboard says that the Theseus scanner isn't working. |
| 9 | A program with the user's own rights can click in any window, close notifications and end the shield by the clock. | No program can prevent that. The shield comes back, and everything that lowers the protection still needs the yes that only the user can give Windows. |
