"""隔離venvで試験し、新規生成物だけをdistへ配置する。"""
import json
import hashlib
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import uuid

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from asana_webapp.release import write_launcher


def run(args):
    subprocess.run([str(arg) for arg in args], cwd=ROOT, check=True)


def build():
    if sys.version_info < (3, 12) or struct.calcsize('P') != 8:
        raise RuntimeError('ビルドにはPython 3.12以降の64bit版が必要です。')
    python = ROOT / '.venv-build/Scripts/python.exe'
    if not python.is_file():
        run([sys.executable, '-m', 'venv', ROOT / '.venv-build'])
    run([python, '-m', 'pip', 'install', '--disable-pip-version-check', '-r', ROOT / 'requirements-build.txt'])
    run([python, '-m', 'unittest', 'discover', '-s', 'tests', '-v'])
    stage = ROOT / 'build' / ('release-' + uuid.uuid4().hex)
    stage.mkdir(parents=True)
    run(['powershell', '-NoProfile', '-File', ROOT / 'scripts/build-webview2-prototype.ps1', '-OutputDirectory', stage / 'native', '-Python', python])
    version = stage / 'version.txt'
    version.write_text("VSVersionInfo(ffi=FixedFileInfo(filevers=(0,1,0,0),prodvers=(0,1,0,0),mask=0x3f,flags=0,OS=0x40004,fileType=1,subtype=0,date=(0,0)),kids=[StringFileInfo([StringTable('041104B0',[StringStruct('FileDescription','Asana WebApp'),StringStruct('ProductName','Asana WebApp'),StringStruct('FileVersion','0.1.0'),StringStruct('ProductVersion','0.1.0')])]),VarFileInfo([VarStruct('Translation',[1041,1200])])])", encoding='utf-8')
    run([python, '-m', 'PyInstaller', '--noconfirm', '--onefile', '--windowed', '--noupx', '--name', 'Asana-WebApp',
         '--distpath', stage / 'package', '--workpath', stage / 'pyinstaller', '--specpath', stage,
         '--version-file', version, '--add-data', str(stage / 'native/Asana-WebApp.exe') + ';native',
         '--icon', ROOT / 'assets/asana.ico', ROOT / 'asana_webapp.py'])
    package = stage / 'package'
    write_launcher(package)
    for name in ['LICENSE', 'README.md']:
        shutil.copy2(ROOT / name, package / name)
    shutil.copytree(ROOT / 'licenses', package / 'licenses')
    shutil.copy2(Path(sys.base_prefix) / 'LICENSE.txt', package / 'licenses/Python-LICENSE.txt')
    pyinstaller_license = next((ROOT / '.venv-build/Lib/site-packages').glob('pyinstaller-*.dist-info/licenses/COPYING.txt'))
    shutil.copy2(pyinstaller_license, package / 'licenses/PyInstaller-COPYING.txt')
    shutil.copytree(ROOT / 'docs', package / 'docs')
    config = json.loads((ROOT / 'build-config.json').read_text(encoding='utf-8-sig'))
    shared = Path(config['sharedTemplates'])
    # An absolute folder is managed outside the release. Never copy its contents into Git.
    if not shared.is_absolute():
        if shared.anchor or not shared.parts or '..' in shared.parts:
            raise ValueError('sharedTemplates には配布フォルダー内の相対パスか絶対パスを指定してください。')
        shutil.copytree(ROOT / 'templates', package / shared)
    (package / 'assets').mkdir()
    shutil.copy2(ROOT / 'assets/README.md', package / 'assets/README.md')
    metadata = {'version': '0.1.0', 'webview2_sdk': '1.0.4402.50', 'architecture': 'x64',
                'runtime': 'installed Evergreen only', 'unit_tests': 'passed',
                'interactive_tests': 'see docs/verification.md; not run by build', 'icon': 'user-supplied mark; see assets/README.md',
                'exe_bytes': (package / 'Asana-WebApp.exe').stat().st_size,
                'exe_sha256': hashlib.sha256((package / 'Asana-WebApp.exe').read_bytes()).hexdigest()}
    (package / 'build-info.json').write_text(json.dumps(metadata, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    # All compilation/tests precede replacement. Never report old dist as a successful build.
    dist = ROOT / 'dist'
    if dist.exists():
        dist.rename(stage / 'previous-dist')
    try:
        package.rename(dist)
    except OSError:
        if (stage / 'previous-dist').exists():
            (stage / 'previous-dist').rename(dist)
        raise
    print(f'ビルド成功: {dist / "Asana-WebApp.exe"} ({(dist / "Asana-WebApp.exe").stat().st_size:,} bytes)')


if __name__ == '__main__':
    try:
        build()
    except Exception as error:
        print(f'ビルド失敗: {error}\n既存のdistは今回の成功物ではありません。', file=sys.stderr)
        raise SystemExit(1)
