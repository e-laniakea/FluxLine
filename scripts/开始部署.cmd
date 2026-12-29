@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "SCRIPT=%~dp0scripts\Quick-Deploy.ps1"
if not exist "%SCRIPT%" set "SCRIPT=%~dp0Quick-Deploy.ps1"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%SCRIPT%"
if errorlevel 1 (
  echo.
  echo Setup stopped. See docs\DEPLOY.md in the extracted folder.
  pause
  exit /b 1
)
endlocal
exit /b 0
