@echo off
setlocal DisableDelayedExpansion
set PYTHONUTF8=1
chcp 65001 >nul
python "%~dp0scripts\build.py"
if errorlevel 1 (
  echo ビルドに失敗しました。上のエラーを確認してください。
  pause
  exit /b 1
)
echo ビルドが完了しました。distフォルダを確認してください。
pause
