import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch, MagicMock

from asana_webapp import runtime


class RuntimeTests(unittest.TestCase):
    def test_waits_for_own_host_and_cleans_payload_after_exit(self):
        child = MagicMock()
        child.__enter__.return_value = child
        payloads = []

        def spawn(command, **kwargs):
            payloads.append(Path(kwargs['env']['ASANA_WA_PAYLOAD_DIR']))
            self.assertTrue(payloads[0].is_dir())
            self.assertEqual(command[0], 'own-host.exe')
            self.assertNotIn('shell', kwargs)
            (payloads[0] / 'WebView2Loader.dll').write_bytes(b'fixture')
            child.wait.return_value = 7
            return child

        with patch.object(runtime, 'host_path', return_value=Path('own-host.exe')), patch.object(runtime.subprocess, 'Popen', side_effect=spawn):
            self.assertEqual(runtime.main(), 7)
        child.wait.assert_called_once()
        self.assertFalse(payloads[0].exists())

    def test_start_failure_reports_error_and_returns_failure(self):
        with patch.object(runtime.subprocess, 'Popen', side_effect=OSError), patch.object(runtime, 'failure') as notify:
            self.assertEqual(runtime.main(), 1)
            notify.assert_called_once()

    def test_frozen_host_path_does_not_depend_on_current_directory(self):
        with patch.object(runtime.sys, 'frozen', True, create=True), patch.object(runtime.sys, '_MEIPASS', 'C:/bundle', create=True):
            self.assertEqual(runtime.host_path(), Path('C:/bundle/native/Asana-WebApp.exe'))
