# Cutter plugin for CorelDRAW (test build 0.2)

Adds a Cut button to CorelDRAW X7 and newer. It exports the selection through CorelDRAW's own HPGL filter
and opens a cutter window with a preview, which sends it to a USB or COM port plotter.

- `src/Addon`: runs inside CorelDRAW (toolbar button, docker, export). Late bound, so not tied to one version.
- `src/Sender`: the cutter window. Also opens PLT files without the plugin.
- `src/Core`: HPGL reading and writing, layout, blade offset, overcut.
- `src/Setup`: installer. Finds CorelDRW.exe under Program Files\Corel.
- `tests`: run with `dotnet build tests -c Release`, then start `Tests.exe`. `tests/Host` shows the button and panel without CorelDRAW.

Build the installer: `dotnet build src/Setup -c Release` (.NET SDK 8; runs on .NET Framework 4.7.2 or newer).

Status: loads in CorelDRAW 2025. Not yet tested: exporting from CorelDRAW after the 0.1.1 fix, and cutting on a real plotter.
No MYCut code is used. Only its way of working was studied.
