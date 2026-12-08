@echo off
setlocal
pushd "%~dp0"
start "" /wait "%~dp0ImageQuickAI.exe" --probe "%~dp0hardware-checks"
echo.
echo Report: "%~dp0hardware-checks"
popd
pause

