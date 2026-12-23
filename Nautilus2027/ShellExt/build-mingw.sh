#!/bin/sh
# Builds dependencies/ShellExt/NautilusShellExt.dll (x64) with MinGW-w64 (Linux, MSYS2 or WSL).
cd "$(dirname "$0")"
x86_64-w64-mingw32-g++ -O2 -s -std=c++17 -shared -static -municode -o ../dependencies/ShellExt/NautilusShellExt.dll \
  NautilusShellExt.cpp NautilusShellExt.def -lole32 -loleaut32 -lshell32 -lshlwapi -luuid -luser32 -lurlmon -ladvapi32
