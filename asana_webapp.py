"""PyInstaller onefileエントリーポイント。UIは同梱C#ホストが所有する。"""
from asana_webapp.runtime import main

if __name__ == '__main__':
    raise SystemExit(main())
