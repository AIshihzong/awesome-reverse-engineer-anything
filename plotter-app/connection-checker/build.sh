#!/bin/sh
# Builds the checker and its tests on Linux. Needs mono-mcs and x86_64-w64-mingw32-windres.
set -e
cd "$(dirname "$0")"; out=${1:-/tmp/plotter-build}; mkdir -p "$out"
(cd src/Checker && x86_64-w64-mingw32-windres --preprocessor=cat -O res app.rc "$out/app.res")
R="-r:System.Windows.Forms -r:System.Drawing -r:System.Core"
mcs -target:winexe -platform:anycpu -optimize -win32res:"$out/app.res" $R -out:"$out/PlotterChecker.exe" src/PlotterLink/*.cs src/Checker/*.cs
mcs $R -main:Tests -out:"$out/Tests.exe" src/PlotterLink/*.cs src/Checker/*.cs tests/Tests.cs
mcs $R -main:Demo -out:"$out/Demo.exe" src/PlotterLink/*.cs src/Checker/*.cs tests/Demo.cs
