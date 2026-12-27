@echo off
rem One-click entry for the voxel collision gate (2026-11-27).
rem Double-click this file, or run it from any shell / any directory.
rem
rem   test-voxel.cmd              full gate (build + 49 tests + tables + e2e), ~2 min
rem   test-voxel.cmd -SkipArena   fast path (~40 s)
rem
rem Headless runs: set CI=1 to suppress the final pause.
setlocal
cd /d "%~dp0.."

echo ============================================
echo  Voxel collision gate
echo  repo: %CD%
echo ============================================

powershell -NoProfile -ExecutionPolicy Bypass -File "tools\test-voxel.ps1" %*
set RC=%ERRORLEVEL%

echo.
if "%RC%"=="0" (
    echo RESULT: ALL PASS
) else (
    echo RESULT: FAILED ^(exit %RC%^)
)

if not defined CI pause
exit /b %RC%
