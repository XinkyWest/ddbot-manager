@echo off
rem ============================================================
rem  Build DDBOTManager.exe (Beta UI: ALAS-style sidebar)
rem  Same zero-dependency toolchain as the stable build.
rem ============================================================
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo ERROR: .NET Framework 4.x csc.exe not found on this machine.
    exit /b 2
)
"%CSC%" /nologo /target:winexe /win32icon:app.ico /platform:x64 /optimize+ /codepage:65001 /warn:0 ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  /resource:avatars\04-normal.png,DDBOTManager.Avatars.04-normal.png ^
  /resource:avatars\04-night.png,DDBOTManager.Avatars.04-night.png ^
  /resource:avatars\06-normal.png,DDBOTManager.Avatars.06-normal.png ^
  /resource:avatars\06-night.png,DDBOTManager.Avatars.06-night.png ^
  /out:DDBOTManager.exe Util.cs Net.cs Versions.cs Main.cs ConfigForm.cs BotConfig.cs SubsPage.cs Templates.cs Onboarding.cs CommandsPage.cs CommandsPageUI.cs SelfUpdate.cs DdbotAdminApi.cs CookieRenew.cs PushMonitorPage.cs ConsoleHostPage.cs MailCommand.cs
if errorlevel 1 (
    echo BUILD FAILED
    exit /b 1
)
echo Build OK 0 error - DDBOTManager.exe
endlocal
