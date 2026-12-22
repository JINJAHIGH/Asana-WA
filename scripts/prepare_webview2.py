"""Microsoft公式SDKの固定版を検証し、必要なファイルだけ展開する。Runtimeは取得しない。"""
import hashlib
import io
from pathlib import Path
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parents[1]
VERSION = '1.0.4402.50'
SHA256 = 'ce932a5fc2e49a050839434eec3d31f8ff0b7cb8e2ffcc79cb541b256f4b1f2b'
URL = f'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/{VERSION}/microsoft.web.webview2.{VERSION}.nupkg'
FILES = (
    'lib/net462/Microsoft.Web.WebView2.Core.dll',
    'lib/net462/Microsoft.Web.WebView2.WinForms.dll',
    'runtimes/win-x64/native/WebView2Loader.dll',
    'LICENSE.txt',
)


def prepare():
    folder = ROOT / 'build/webview2-sdk'
    folder.mkdir(parents=True, exist_ok=True)
    package = folder / f'{VERSION}.nupkg'
    data = package.read_bytes() if package.is_file() else urllib.request.urlopen(URL, timeout=60).read()
    if hashlib.sha256(data).hexdigest() != SHA256:
        raise ValueError('WebView2 SDKのハッシュが一致しません。ビルドを停止しました。')
    package.write_bytes(data)
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        for name in FILES:
            (folder / Path(name).name).write_bytes(archive.read(name))
    notice = ROOT / 'licenses/WebView2-LICENSE.txt'
    if notice.is_file() and notice.read_bytes() != (folder / 'LICENSE.txt').read_bytes():
        raise ValueError('WebView2ライセンスが変わりました。確認が必要です。')
    return folder


if __name__ == '__main__':
    print('WebView2 SDK:', prepare())
