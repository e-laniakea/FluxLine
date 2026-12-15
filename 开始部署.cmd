@echo off
setlocal EnableExtensions DisableDelayedExpansion
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0tools\Quick-Deploy.ps1"
if errorlevel 1 (
  echo.
  echo Setup stopped. See GitHub deployment guide in the extracted folder.
  pause
  exit /b 1
)
endlocal
exit /b 0
