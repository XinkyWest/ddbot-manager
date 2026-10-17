@echo off
setlocal
title CodeBuddy CLI Login
set "CODEBUDDY_CONFIG_DIR=%USERPROFILE%\.codex\executors\codebuddy-auth"
set "PATH=C:\Program Files\nodejs;%PATH%"
cd /d "%USERPROFILE%\.codex\worktrees\ddmanager-workbuddy\DDManager"
echo This is the official standalone CodeBuddy CLI.
echo It uses a separate profile and does not replace WorkBuddy.
echo Select Chinese Site, then finish login in your browser.
echo Do not paste passwords, verification codes or API keys into chat.
echo.
call "%USERPROFILE%\.codex\tools\codebuddy-cli\node_modules\.bin\codebuddy.cmd" --strict-mcp-config --mcp-config "%~dp0empty-mcp.json" /login
echo.
echo Login window finished. Return to Codex after authorization.
pause
endlocal
