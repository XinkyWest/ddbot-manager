@echo off
rem build the download-guard + tutorial-channel2 probe (persistent regression asset)
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" -nologo -target:exe -platform:anycpu -codepage:65001 -warn:0 ^
  -r:System.Windows.Forms.dll -r:System.Drawing.dll ^
  -debug:full -out:DlGuardProbe.exe DlGuardProbe.cs
if errorlevel 1 echo BUILD FAILED & exit /b 1
echo Build OK: DlGuardProbe.exe
