@echo off
setlocal DisableDelayedExpansion
pushd "%~dp0.."
python -m asana_webapp.release --preview
if errorlevel 1 goto failed
call build\Asana-WebApp_PREVIEW.cmd
popd
exit /b 0
:failed
echo Animation preview could not start.
popd
pause
exit /b 1
