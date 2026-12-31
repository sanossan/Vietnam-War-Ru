import tempfile
from pathlib import Path
import unittest
from unittest.mock import patch

import lab
import planner


class PlannerTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.result = self.root / "runs/sample/results.json"
        self.result.parent.mkdir(parents=True)
        self.result.write_text("{}", encoding="utf-8")
        self.result.with_name("report.md").write_text("ok", encoding="utf-8")
        self.keys = {"menu":"a", "world":"b"}
        self.history = {}
        planner.remember(self.history, "us", self.keys, self.keys, self.result, True)

    def plan(self, side="us", changed=True):
        return planner.plan(self.keys,side,self.history,self.keys,changed,self.root)[0]

    def test_change_only_one_group(self):
        self.assertEqual(self.plan(), [])
        self.keys["menu"] = "new"
        self.assertEqual(self.plan(), ["menu"])

    def test_sides_and_forced_run(self):
        self.assertEqual(self.plan("vc"), ["menu","world"])
        self.assertEqual(self.plan(changed=False), ["menu","world"])

    def test_changed_or_missing_evidence(self):
        self.result.write_text("modified")
        self.assertEqual(self.plan(), ["menu","world"])

    def test_missing_report(self):
        self.result.with_name("report.md").unlink()
        self.assertEqual(self.plan(), ["menu","world"])
        self.result.unlink()
        self.assertEqual(self.plan(), ["menu","world"])

    def test_failure_removes_previous_success(self):
        planner.remember(self.history,"us",["menu"],self.keys,self.result,False)
        self.assertEqual(self.plan(), ["menu"])

    def test_scope_and_shared_changes(self):
        with patch.object(planner,"LOCALE",self.root):
            before = planner.signatures()
            (self.root/"text-trade.tsv").write_text("sample")
            scoped = planner.signatures()
            self.assertEqual(before["menu"],scoped["menu"])
            self.assertNotEqual(before["world"],scoped["world"])
            (self.root/"templates.tsv").write_text("template")
            global_change = planner.signatures()
            self.assertTrue(all(global_change[g] != scoped[g] for g in planner.GROUPS))

    def test_stable_group_order(self):
        self.assertEqual(planner.groups(["career","menu","career"]), ["menu","career"])
        with self.assertRaises(RuntimeError):
            planner.groups(["unknown"])

    def test_hud_only_is_not_a_live_equipment_run(self):
        self.assertIn("hud", planner.FIELD)
        self.assertIn("hud", planner.groups(["all"]))
        self.assertEqual(planner.groups(["hud"]), ["hud"])
        info = dict(errors=[], screens=[], diagnostic=["hud.weapon.M16A1XM148MainUI.MagazinesLeftText"])
        valid = "Loading [Vietnam War — русский язык 0.11.0]\nru: 123 строк."
        planner.validate_session(info, ["hud"], valid, "0.11.0", 123)
        self.assertEqual(info["errors"], [])
        planner.validate_session(info, ["equipment"], valid, "0.11.0", 123)
        self.assertEqual(len(info["errors"]), 1)

    def test_plugin_failure_or_missing_group(self):
        info = dict(errors=[], screens=["menu.general"], diagnostic=["slots.filled"])
        valid = "Loading [Vietnam War — русский язык 0.11.0]\nru: 123 строк."
        planner.validate_session(info,["menu","slots"],valid,"0.11.0",123)
        self.assertEqual(info["errors"],[])
        planner.validate_session(info,["combat"],valid+"\n[Error  :QA] failed","0.11.0",124)
        self.assertEqual(len(info["errors"]),3)

    def test_unknown_profile_is_rejected(self):
        gm = self.root/lab.GM
        gm.parent.mkdir()
        for value in (b"other",b"ThoriumGameLab Vietnam War Vietnam War"):
            gm.write_bytes(value)
            with self.assertRaises(RuntimeError):
                lab.isolated_gm(self.root)
        original = b"ThoriumGameLab\0Vietnam War"
        gm.write_bytes(original)
        self.assertEqual(lab.isolated_gm(self.root), b"\0".join(x.encode() for x in lab.PROFILE))
        self.assertEqual(gm.read_bytes(),original)


if __name__=="__main__":
    unittest.main()
