@echo off
rem build the shroud click-through probe (persistent regression asset; probe exe output here)
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" -nologo -target:exe -platform:anycpu -codepage:65001 -warn:0 ^
  -r:System.Windows.Forms.dll -r:System.Drawing.dll ^
  -out:ShroudProbe.exe ShroudProbe.cs
if errorlevel 1 echo BUILD FAILED & exit /b 1
echo Build OK: ShroudProbe.exe
