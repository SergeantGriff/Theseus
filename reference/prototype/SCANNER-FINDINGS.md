# Scanner deep read (2026-12-30) - goes into the blueprint
Base: Minecraft Mod Malware Checker (MIT, HEAD 65a9871, 367/367 own tests pass here). ~190 rules. By far the strongest. Keep as the core.
Other scanners add little code, some knowledge:
- nekodetector + jNeedle: exact fractureiser (3 patterns), Skyrage, SessionLogger, YoinkRat, WeirdUtils. jNeedle contains nekodetector's patterns.
- jSus (0BSD, 2023): long list of theft targets + old campaign markers. Exact text only. Its single-API rules (reflection, exec) are too noisy: do not take.
- MCAntiMalware (GPL3): server plugins only (Bukkit). 281 families, mostly chat passwords/author names. Take nothing but optionally the 349 file fingerprints. Its "any Runtime.exec = malware" rule and author blacklists: never.
Measured: 296 theft markers from jSus+jNeedle, one per test jar: checker leaves 191 green. Not one of the 296 appears in 285 real jars (87 + 198), so they are safe to add.
  3 general rules replace 32 of them: browser folders on Mac/Linux + old Edge paths; database queries for saved passwords/cards/cookies; FileZilla logins. 0 hits on 285 real jars. Rest = exact campaign markers (Skyrage, YoinkRat, MoneyRat, Thicc, blurry.wtf).
New for Theseus:
1. UPDATE CHECK ("new powers"): list what each version can do (internet, start programs, load code, native code, login token, type commands, screen/keys, clipboard, decrypt, edit jars, other apps' folders, server op) per own code and per bundled library; compare with the backed-up version.
   183 real updates, 15 mods: own code gained a power in 1 (goml 1.18.1 -> internet, only to Mojang's official session server; allowlist it). Including bundled libraries: 4 (all official Fabric/Velocity libs). Compare only by real version order.
   104 malicious test jars planted in the 87 mods (9048 mixes): 90.9% show at least one new power. Weakest: mods that already do a lot (crash helpers and profilers, 49% to 59%). 63 of 87 mods have no powers in own code. Add server-op + jar-rewrite through zip file system powers (both missed). A new power alone = suspicious (hold + explain), never quarantine alone.
2. MOD DNA (learned-sample false match: 3 of 6364) (idea from Rempart's Immune memory): fingerprints of method shape ignoring names/text. Next version of same mod recognised 143/144; learned from quarantined mods after removing anything found in the user's clean mods. Match >=30%. Needs >=8 methods of >=25 steps, so tiny malware is not covered. Alone = strong clue, not proof.
3. RULE TRIAL (Rempart RuleHold): new or updated rules run on the user's own clean mods first; a rule that suddenly flags one can only warn, not quarantine.
4. INDEPENDENT CLUES (Rempart DecisionCenter/Detective lenses): two rules reading the same thing are one clue.
5. FAKE LIBRARY (Rempart LibraryIdentity): bundled library that uses a well-known name but is not the known file.
Considered, not now: split-across-mods check (5 innocent pairs in the 87: too noisy). Rempart's trained model is for Windows programs, does not read jars.
Limits: malicious samples are the checker author's harmless test jars plus our own fakes, not live malware.
Scripts: reference/research
