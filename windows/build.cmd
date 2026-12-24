@echo off
rem Builds EarSwitch.exe with the C# compiler that ships with Windows.
cd /d "%~dp0"
if not exist out mkdir out
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:anycpu /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:out\EarSwitch.exe src\*.cs
