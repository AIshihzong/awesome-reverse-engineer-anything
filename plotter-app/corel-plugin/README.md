# Cutter plugin for CorelDRAW (test build 0.2.1)

Adds a Cut button to CorelDRAW X7 and newer. It exports the selection through CorelDRAW's own HPGL filter
and opens a cutter window with a preview, which sends it to a USB or COM port plotter.

- `src/Addon`: runs inside CorelDRAW (toolbar button, docker, export). Late bound, so not tied to one version.
- `src/Sender`: the cutter window. Also opens PLT files without the plugin.
- `../connection-checker/src/PlotterLink`: shared code that finds the plotter and sends to it.
- `src/Core`: HPGL reading and writing, layout, blade offset, overcut.
- `src/Setup`: installer. Finds CorelDRW.exe under Program Files\Corel.
- `tests`: run with `dotnet build tests -c Release`, then start `Tests.exe`. `tests/Host` shows the button and panel without CorelDRAW.

Build the installer: `dotnet build src/Setup -c Release` (.NET SDK 8; runs on .NET Framework 4.7.2 or newer).

Status: loads in CorelDRAW 2025 and exports a design at the right size. Not yet tested on a real plotter.
No MYCut code is used. Only its way of working was studied.
