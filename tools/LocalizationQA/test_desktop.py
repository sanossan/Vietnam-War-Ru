"""Verify the background launcher without starting Unity or moving the cursor."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

if sys.platform == "win32":
    import desktop


@unittest.skipUnless(sys.platform == "win32", "Windows desktops")
class DesktopTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.cwd = Path(temp.name) / "Проверка с пробелами"
        self.cwd.mkdir()

    def test_child_desktop_and_arguments(self):
        # Inspect the actual desktop from inside a harmless child process.
        code = """
import ctypes as ct
from ctypes import wintypes as wt
import os, sys
from pathlib import Path
sys.path.insert(0,sys.argv[1])
import desktop
user = desktop.user32
user.GetThreadDesktop.restype = wt.HANDLE
handle = user.GetThreadDesktop(ct.windll.kernel32.GetCurrentThreadId())
name = ct.create_unicode_buffer(256)
if not user.GetUserObjectInformationW(handle, 2, name, ct.sizeof(name), None):
    raise ct.WinError(ct.get_last_error())
if desktop.receives_input(handle):
    raise RuntimeError("Interactive desktop")
Path("result").write_text(name.value + "|" + os.environ["QA_TEST"] + "|" + sys.argv[2], encoding="utf-8")
sys.exit(17)
"""
        args = [sys.executable, "-B", "-c", code, Path(desktop.__file__).parent, 'путь "с пробелами"']
        result = desktop.run_isolated(args, self.cwd, dict(os.environ, QA_TEST="США"), 10)
        self.assertEqual(result, 17)
        self.assertRegex((self.cwd/"result").read_text(encoding="utf-8"),
                         r'^VietnamRuQA_[0-9a-f]{32}\|США\|путь "с пробелами"$')

    def test_refuses_interactive_desktop(self):
        with patch.object(desktop, "receives_input", return_value=True), \
                patch.object(desktop, "create_process") as create:
            with self.assertRaisesRegex(RuntimeError, "ввод пользователя"):
                desktop.run_isolated([sys.executable], self.cwd, os.environ, 1)
            create.assert_not_called()

    def test_timeout(self):
        with self.assertRaises(subprocess.TimeoutExpired):
            desktop.run_isolated([sys.executable, "-B", "-c", "import time; time.sleep(10)"],
                                 self.cwd, os.environ, .2)
