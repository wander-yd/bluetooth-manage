#!/bin/sh
# Builds and tests the laptop program on Linux with Mono (apt: mono-mcs libmono-system-windows-forms4.0-cil).
# On Windows, build.cmd does the same with the compiler that ships with Windows. Keep to C# 5 for it.
set -e
cd "$(dirname "$0")"
mkdir -p out
REFS="-r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll"
mcs -langversion:5 -codepage:utf8 -warnaserror- -main:Tests $REFS -out:out/Tests.exe src/*.cs tests/*.cs
mono out/Tests.exe
mcs -langversion:5 -codepage:utf8 -optimize+ -target:winexe -platform:anycpu $REFS -out:out/EarSwitch.exe src/*.cs
