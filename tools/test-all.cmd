@echo off
rem One-click entry for the FULL gate (2026-11-27).
rem
rem POLICY: the full gate is run only on the user's explicit command.
rem Day-to-day iteration uses tools\test-voxel.cmd (the voxel sub-gate).
rem
rem   test-all.cmd              full gate (~200 s)
rem   test-all.cmd -NoDllRebuild   verify without touching the committed DLL
rem
rem Headless runs: set CI=1 to suppress the final pause.
setlocal
cd /d "%~dp0.."

echo ============================================
echo  Full gate (test-all.ps1)
echo  repo: %CD%
echo ============================================

powershell -NoProfile -ExecutionPolicy Bypass -File "tools\test-all.ps1" %*
set RC=%ERRORLEVEL%

echo.
if "%RC%"=="0" (
    echo RESULT: ALL PASS
) else (
    echo RESULT: FAILED ^(exit %RC%^)
)

if not defined CI pause
exit /b %RC%
