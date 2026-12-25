@echo off
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (echo This PC is missing the .NET Framework 4 compiler. & pause & exit /b 1)
"%CSC%" /nologo /codepage:65001 /platform:x64 /target:winexe /out:LandingCoach.exe src\*.cs > build.txt 2>&1
if not exist LandingCoach.exe (type build.txt & pause & exit /b 1)
start "" LandingCoach.exe --demo
