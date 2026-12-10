@echo off
setlocal
rem KhaiUSAGE uninstall: works from the zip folder and from the install folder (scripts\uninstall.ps1 sits next to it).
rem From the install folder, uninstall.cmd itself is deleted only after this window has closed.
if not exist "%~dp0scripts\uninstall.ps1" goto missing
set "KHAIUSAGE_DONE_FLAG=%TEMP%\KhaiUSAGE-uninstall-%RANDOM%%RANDOM%.done"
if exist "%KHAIUSAGE_DONE_FLAG%" del "%KHAIUSAGE_DONE_FLAG%"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\uninstall.ps1" %*
set "KU_EXIT=%ERRORLEVEL%"
rem The script writes the flag file when it has run to its end and shown its own messages.
if exist "%KHAIUSAGE_DONE_FLAG%" (
  del "%KHAIUSAGE_DONE_FLAG%"
  exit /b %KU_EXIT%
)
rem Otherwise it stopped before it could (for example an invalid argument): keep the window open.
if not "%KU_EXIT%"=="0" (
  echo.
  echo KhaiUSAGE uninstall could not run ^(PowerShell exit code %KU_EXIT%^). See the message above.
  pause
)
exit /b %KU_EXIT%

:missing
echo.
echo KhaiUSAGE uninstall: "%~dp0scripts\uninstall.ps1" was not found.
echo Please extract the whole zip first ^(right-click the zip, Extract All^), then run uninstall.cmd
echo from the extracted folder. Do not run it from inside the zip viewer.
echo.
pause
exit /b 1
