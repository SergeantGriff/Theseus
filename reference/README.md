# Reference

Nothing in this folder is part of Theseus. It's what was learned and tried before the build started, kept so that any stage can be checked against it.

- `prototype/` is the tested scanning core (C#, run with mono on Linux), the mod opener and their tests. The blueprint is newer and wins wherever they differ.
- `research/` has the update check, Mod DNA and the 296 malware markers.
- `fake-mods/` has the scripts that ran the harmless fake mods through the mod checker. The fakes' own source was missing from the build kit.

Known mistake in the prototype: `Engine.Judge` treats every "orange" rating as serious. "Needs review" is orange, but it has to be a weak flag.

The marker list contains malware patterns as plain text. They're harmless, but an antivirus may react to them.
