import tempfile
import unittest
from pathlib import Path
from asana_webapp.release import launcher_text, write_launcher


class LauncherTests(unittest.TestCase):
    def test_portable_package_and_notice(self):
        with tempfile.TemporaryDirectory(prefix='Asana 試験 ') as root:
            folder = Path(root) / '日本語 空白 & % !'
            write_launcher(folder)
            cmd = (folder / 'Asana-WebApp_START.cmd').read_bytes()
            self.assertIn(b'%~dp0Asana-WebApp.exe', cmd)
            self.assertNotIn(str(folder).encode('utf-8'), cmd)
            self.assertNotIn(b'\r\r\n', cmd)
            notice = (folder / 'Asana-WebApp_START.NOTICE.txt').read_text(encoding='utf-8')
            self.assertIn('Apache License', notice)
            self.assertIn('MIT License', notice)
            self.assertIn('OpenAI', notice)

    def test_preview_uses_production_renderer(self):
        production, preview = launcher_text(), launcher_text(True)
        self.assertEqual(production.replace('$false)', '$true)'), preview)
        self.assertIn('if (!preview)', preview)
        self.assertIn('Asanaを起動しています...', preview)
        self.assertIn(r'Local\\AsanaWA-Launching', preview)

    def test_no_policy_or_profile_override(self):
        cmd = launcher_text().lower()
        for forbidden in ('executionpolicy', 'bypass', 'user-data-dir', 'remote-debugging', 'notifyicon', 'resident('):
            self.assertNotIn(forbidden, cmd)


if __name__ == '__main__':
    unittest.main()
