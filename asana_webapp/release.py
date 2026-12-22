"""Potion由来の自己完結CMD。実設定を参照せず描画コードを同梱する。"""
import base64
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def launcher_text(preview=False, preview_logo=None):
    source = (ROOT / 'asana_webapp/native/Launcher.cs').read_text(encoding='utf-8-sig')
    logo = Path(preview_logo) if preview and preview_logo else ROOT / 'assets/asana.png'
    png = base64.b64encode(logo.read_bytes()).decode('ascii') if logo.is_file() else ''
    icon = ROOT / 'assets/asana.ico'
    ico = base64.b64encode(icon.read_bytes()).decode('ascii') if icon.is_file() else ''
    # パスをPowerShellのコード文字列に展開しない。UNCでも作業フォルダ変更は不要。
    header = '''@echo off
setlocal DisableDelayedExpansion
chcp 65001 >nul
set "ASANA_WA_LAUNCHER=%~f0"
set "ASANA_WA_TARGET=%~dp0Asana-WebApp.exe"
start "" "%SystemRoot%\\System32\\WindowsPowerShell\\v1.0\\powershell.exe" -NoLogo -NoProfile -NonInteractive -STA -WindowStyle Hidden -Command "try { $s=[IO.File]::ReadAllText($env:ASANA_WA_LAUNCHER,[Text.Encoding]::UTF8); & ([scriptblock]::Create(($s -split '(?m)^# ASANA-WA-SCRIPT\\r?$',2)[1])) } catch { Add-Type -AssemblyName System.Windows.Forms; [void][Windows.Forms.MessageBox]::Show('起動演出を開始できません。PowerShell・Add-Typeの利用可否を管理担当者に確認するか、EXEを直接起動してください。','Asana WebApp') }"
exit /b
# ASANA-WA-SCRIPT
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -ReferencedAssemblies System.Windows.Forms,System.Drawing,System.Core -TypeDefinition @'
'''
    return (header + source + "\n'@\n" +
            f"[Launcher]::IconBytes=[Convert]::FromBase64String('{ico}')\n" +
            f"[Launcher]::Launch($env:ASANA_WA_TARGET,[Convert]::FromBase64String('{png}'),${str(preview).lower()})\n").replace('\n', '\r\n')


def write_launcher(folder):
    folder.mkdir(parents=True, exist_ok=True)
    (folder / 'Asana-WebApp_START.cmd').write_bytes(launcher_text().encode('utf-8'))
    (folder / 'Asana-WebApp_START.NOTICE.txt').write_bytes((ROOT / 'licenses/animation-NOTICE.txt').read_bytes())


if __name__ == '__main__':
    import sys
    if '--preview' in sys.argv:
        folder = ROOT / 'build'
        folder.mkdir(exist_ok=True)
        (folder / 'Asana-WebApp_PREVIEW.cmd').write_bytes(launcher_text(True).encode('utf-8'))
    else:
        write_launcher(ROOT / 'dist')
