# TOOL VIETSUB release repository

The Server reads the latest desktop release from:

`Releases/<channel>/<platform>/latest.json`

For the stable Windows build this is `Releases/stable/win-x64/latest.json`.
Keep the installer beside the manifest. Publish artifacts are intentionally not
committed to Git. Use `TOOL_VIETSUB_SETUP/Publish-Release.ps1` to create the
installer, hash it, and write a signed manifest.
