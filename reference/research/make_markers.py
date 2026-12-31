"""Builds src/Theseus.Opener/Data/markers.json from markers.json: how much each of the 296 markers says on its own.

known  = a malware campaign's own server, class or message. Nothing else has a reason to contain it. Quarantine.
target = something only a thief looks for, or part of a stealer's report. The mod needs review.
hint   = real malware used it, but a normal mod could too, such as "C:\\Users\\". One mild flag.

A marker counts only when a whole text in the code is exactly the marker. "within" marks the ones long and special enough
to count inside a longer text as well.
"""
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
M = json.load(open(os.path.join(HERE, "markers.json"), encoding="utf-8"))

# jSus lists these as strong clues, but they belong to one campaign and nobody else.
KNOWN_PARTS = [
    "pastebin.com/raw/", "dengimod.cf", "yoink.site", "qqTechnologies", "justice4qq", "manatee.technology", "skyrage", "first.throwable.in",
    "welp he fell for it", "Server is running Backdoor", "Thicc", "thicc", "blurry.wtf", "apiloader", "APILoader", "the rat is running",
    "PASSWORD: %s", "CARD: %s", "HOST KEY: %s", "LAST USED: %s", "[PASSWORDS]", "[DISCORD INFO]", "[CRYPTO]", "Discord token[s]",
    "Additional discord data", "loader credentials", "MultiMC accounts.json: ", "FileZilla hosts", "Browser Credit Cards",
    "aHR0cHM6Ly9hcGkubWluZWNyYWZ0Zm9yY2VvcC5jb20v", "@everyone NEW LOG", "KguQvFBPWsHhudivS2ccf", "kernel-certs-debug",
]
HINTS = {
    "C:\\Users\\", "$USER_HOME$", "wireshark", "tasklist.exe", "ps -e -o command", "wmic process get name,executablepath", "Steam/config/",
    "HKLM\\SOFTWARE\\WOW6432Node\\Valve\\Steam", "/AppData/Roaming/JetBrains/", "/options/recentProjects.xml", '<option name="recentPaths">',
    '<item key="project_location" ', "/eclipse/configuration/.settings/org.eclipse.ui.ide.prefs", "302094807046684672",
    "=========[MINECRAFT]=========\n", "=========[OTHER]=========\n", "=========[STEAM]=========\n", "=========[SYSTEM INFO]=========\n",
    "\nMinecraft data: \n", "\nJourneyMap waypoints: \n", "REPLACE HEREEEE", "-Dgnu=", "/plugi", "LWphc", "LWphcg",
}
FAMILY = [("skyrage", "Skyrage"), ("first.throwable", "Skyrage"), ("KguQvFBP", "Skyrage"), ("kernel-certs", "Skyrage"), ("plugin-config.bin", "Skyrage"),
          ("n-config.bin", "Skyrage"), ("yoink.site", "YoinkRat"), ("the rat is running", "YoinkRat"), ("hicc", "Thicc Industries"), ("blurry.wtf", "blurry"),
          ("ibHVycnkud3Rm", "blurry"), ("qqTech", "qqbackdoor"), ("justice4qq", "qqbackdoor"), ("manatee", "manatee stealer"), ("PILoader", "fake APILoader"),
          ("apiloader", "fake APILoader"), ("libWebGL64", "fractureiser"), ("files-8ie", "fractureiser"), ("85.217.144.130", "fractureiser"),
          ("aHR0cHM6Ly9hcGkubWluZWNyYWZ0Zm9yY2VvcC5jb20v", "Force Op")]

out = []
for m in M:
    t, group = m["text"], m["group"]
    level = "known" if group in ("virusStrings", "VIRUS") or m["source"] == "jneedle" else "target" if group in ("strongSusStrings", "STRONG_SUS") else "hint"
    if t in HINTS:
        level = "hint"
    elif any(p in t for p in KNOWN_PARTS):
        level = "known"
    row = {"text": t, "level": level}
    family = next((f for part, f in FAMILY if part in t), None)
    if family and level == "known":
        row["family"] = family
    if level == "known" and len(t.strip()) >= 14:
        row["within"] = True
    out.append(row)
json.dump(out, open(os.path.join(HERE, "..", "..", "src", "Theseus.Opener", "Data", "markers.json"), "w", encoding="utf-8", newline="\n"), indent=1, ensure_ascii=False)
print(len(out), {k: sum(r["level"] == k for r in out) for k in ("known", "target", "hint")})
if __name__ == "__main__":
    for r in out:
        if r["level"] == "known":
            print(" known |", r.get("family", "-"), "|", r.get("within", False), "|", r["text"][:90].replace("\n", "\\n"))
