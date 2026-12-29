# Plotter connection checker

- `PlotterChecker.exe`: Windows connection checker 0.1. Needs .NET Framework 4, which Windows 8 and later include.
- `src/PlotterLink`: shared library that finds plotters and sends HPGL. The CorelDRAW plugin is meant to use this copy.
- `src/Checker`: the checker window.
- `tests`: `Tests.exe` runs anywhere; `serial_test.py` plays a plotter on a COM port (Linux); `Demo.exe` opens the window with made-up devices.
- `build.sh`: builds everything on Linux with mono-mcs and mingw windres.

Not yet run on real Windows or with a real plotter.
