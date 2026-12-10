@echo off
setlocal
rem KhaiUSAGE setup: double-click this file. Runs scripts\setup.ps1 with ExecutionPolicy Bypass for this process only.
if not exist "%~dp0scripts\setup.ps1" goto missing
set "KHAIUSAGE_DONE_FLAG=%TEMP%\KhaiUSAGE-setup-%RANDOM%%RANDOM%.done"
if exist "%KHAIUSAGE_DONE_FLAG%" del "%KHAIUSAGE_DONE_FLAG%"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\setup.ps1" %*
set "KU_EXIT=%ERRORLEVEL%"
rem The script writes the flag file when it has run to its end and shown its own messages.
if exist "%KHAIUSAGE_DONE_FLAG%" (
  del "%KHAIUSAGE_DONE_FLAG%"
  exit /b %KU_EXIT%
)
rem Otherwise it stopped before it could (for example an invalid argument): keep the window open.
if not "%KU_EXIT%"=="0" (
  echo.
  echo KhaiUSAGE setup could not run ^(PowerShell exit code %KU_EXIT%^). See the message above.
  pause
)
exit /b %KU_EXIT%

:missing
echo.
echo KhaiUSAGE setup: "%~dp0scripts\setup.ps1" was not found.
echo Please extract the whole zip first ^(right-click the zip, Extract All^), then run setup.cmd
echo from the extracted folder. Do not run it from inside the zip viewer.
echo.
pause
exit /b 1
