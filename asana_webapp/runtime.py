"""自分で起動したUIホストだけを待機し、終了後に展開物を片付ける。"""
import ctypes
import os
from pathlib import Path
import subprocess
import sys
import tempfile


def host_path():
    if getattr(sys, 'frozen', False):
        return Path(sys._MEIPASS) / 'native/Asana-WebApp.exe'
    return Path(__file__).resolve().parents[1] / 'build/webview2-prototype/Asana-WebApp.exe'


def failure():
    name = os.environ.get('ASANA_WA_READY_EVENT')
    if name:
        kernel = ctypes.WinDLL('kernel32', use_last_error=True)
        kernel.OpenEventW.argtypes = [ctypes.c_uint32, ctypes.c_bool, ctypes.c_wchar_p]
        kernel.OpenEventW.restype = ctypes.c_void_p
        kernel.SetEvent.argtypes = [ctypes.c_void_p]
        kernel.CloseHandle.argtypes = [ctypes.c_void_p]
        handle = kernel.OpenEventW(2, False, name + '-Failed')
        if handle:
            kernel.SetEvent(handle)
            kernel.CloseHandle(handle)
    ctypes.windll.user32.MessageBoxW(None, '本体を起動できません。配布物を再展開し、実行許可と空き容量を確認してください。', 'Asana WebApp', 16)


def main():
    try:
        with tempfile.TemporaryDirectory(prefix='Asana-WA-', ignore_cleanup_errors=True) as directory:
            root = Path(sys.executable).parent if getattr(sys, 'frozen', False) else Path(__file__).resolve().parents[1]
            environment = dict(os.environ, ASANA_WA_PAYLOAD_DIR=directory, ASANA_WA_APP_DIR=str(root))
            # No shell, no Edge detection/termination, no global settings or profile copying.
            with subprocess.Popen([str(host_path()), *sys.argv[1:]], env=environment,
                                  creationflags=subprocess.CREATE_NO_WINDOW) as process:
                return process.wait()
    except OSError:
        failure()
        return 1
