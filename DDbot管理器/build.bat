@echo off
rem ============================================================
rem  Build DDBOTManager.exe using the C# compiler that ships
rem  with Windows itself (.NET Framework 4.x). No dev environment
rem  or SDK installation is required on any machine.
rem  Source files are UTF-8 (Chinese comments) -> /codepage:65001
rem ============================================================
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo ERROR: .NET Framework 4.x csc.exe not found on this machine.
    exit /b 2
)
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /warn:0 ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  /out:DDBOTManager.exe Util.cs Net.cs Versions.cs Main.cs ConfigForm.cs BotConfig.cs SubsPage.cs Templates.cs Onboarding.cs
if errorlevel 1 (
    echo BUILD FAILED
    exit /b 1
)
echo Build OK: DDBOTManager.exe
endlocal
