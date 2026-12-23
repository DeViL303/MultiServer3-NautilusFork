@echo off
rem Builds dependencies\ShellExt\NautilusShellExt.dll (x64) with Visual Studio's C++ tools.
rem Run from an "x64 Native Tools Command Prompt for VS".
cd /d "%~dp0"
cl /nologo /O2 /LD /EHsc /std:c++17 /DUNICODE /D_UNICODE NautilusShellExt.cpp /Fe:..\dependencies\ShellExt\NautilusShellExt.dll /link /DEF:NautilusShellExt.def ole32.lib shell32.lib shlwapi.lib urlmon.lib advapi32.lib user32.lib
del /q NautilusShellExt.obj ..\dependencies\ShellExt\NautilusShellExt.exp ..\dependencies\ShellExt\NautilusShellExt.lib 2>nul
