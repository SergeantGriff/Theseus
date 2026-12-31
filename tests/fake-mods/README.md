# Fake bad mods

These are harmless imitations of what bad mods do, for testing the scanner. They are not malware.

- Nothing ever runs them. The scanner only reads them.
- Every address in them ends in `.invalid`, which can't exist on the internet.
- They're built from this source each time (`scripts/build_fakes.py`), and the finished files are never kept here.

`stubs/` has empty stand-ins for the parts of Minecraft and Fabric that the fakes mention, so they can be built without either.
