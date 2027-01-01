import tempfile
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

import lab
import run


class LabTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.game = self.root / "common/VietnamWar"
        (self.game / lab.DATA).mkdir(parents=True)
        (self.game / lab.INFO).write_text("ThoriumGameLab\nVietnam War")
        self.manifest = self.root / f"appmanifest_{lab.APP}.acf"
        self.original = f'"appid" "{lab.APP}"\n"installdir" "VietnamWar"\n"buildid" "{lab.BUILD}"\n"StateFlags" "4"'
        self.manifest.write_text(self.original)

    def test_incomplete_or_wrong_build(self):
        self.assertEqual(lab.steam_game(self.game),self.game.resolve())
        for wrong in [self.original.replace(lab.BUILD,"000"),self.original.replace(lab.APP,"000"),
                      self.original.replace('"4"','"6"'),self.original.replace("VietnamWar","Other")]:
            self.manifest.write_text(wrong)
            with self.assertRaises(RuntimeError):
                lab.steam_game(self.game)

    def test_no_copy_from_another_lab(self):
        (self.game / lab.INFO).write_text("\n".join(lab.PROFILE))
        with self.assertRaises(RuntimeError):
            lab.steam_game(self.game)

    def test_refuse_non_workspace_lab(self):
        with self.assertRaises(RuntimeError):
            lab.local_dir(lab.ROOT/"src")

    @unittest.skipUnless(sys.platform == "win32", "Windows desktops")
    def test_batch_launch_without_interactive_fallback(self):
        config = self.game/"BepInEx/config/vietnamwar.ru.cfg"
        config.parent.mkdir(parents=True)
        config.write_text("Russian = true")
        with patch.object(lab, "ROOT", self.root), patch.object(lab, "GAME", self.game), \
                patch.object(lab, "QA", self.root), patch.object(lab, "ensure_idle"), \
                patch.object(lab, "verify"), patch("lab.subprocess.Popen") as popen, \
                patch("desktop.run_isolated", side_effect=PermissionError("desktop")) as isolated:
            with self.assertRaisesRegex(PermissionError, "desktop"):
                lab.launch(self.game, self.root/".work", "us-restart", "us", ["save"])
            popen.assert_not_called()
            args = isolated.call_args.args[0]
            self.assertIn("-ru-qa", args)
            self.assertIn("-batchmode", args)
            self.assertNotIn("-nographics", args)
            self.assertEqual(isolated.call_args.args[2]["RU_QA_WAIT_ARMOURER"], "0")
            self.assertEqual(isolated.call_args.args[2]["RU_QA_WAIT_DELIVERY"], "0")
            for groups, flag, timeout in [(["equipment"], "1", 2760), (["combat"], "0", 360),
                                          (["save"], "0", 360), (["river"], "0", 360)]:
                with self.assertRaisesRegex(PermissionError, "desktop"):
                    lab.launch(self.game, self.root/".work", "vc", "vc", groups, wait_for_delivery=True)
                self.assertEqual(isolated.call_args.args[2]["RU_QA_WAIT_DELIVERY"], flag)
                self.assertEqual(isolated.call_args.args[3], timeout)
            for groups, flag, timeout in [(["equipment"], "1", 840), (["save"], "0", 360),
                                          (["service"], "0", 840), (["river"], "0", 360), (["air"], "0", 360)]:
                with self.assertRaisesRegex(PermissionError, "desktop"):
                    lab.launch(self.game, self.root/".work", "us", "us", groups, wait_for_armourer=True)
                self.assertEqual(isolated.call_args.args[2]["RU_QA_WAIT_ARMOURER"], flag)
                self.assertEqual(isolated.call_args.args[3], timeout)

    def test_transport_careers_require_us_equipment(self):
        for change in ({"groups": "combat"}, {"changed": True}, {"static": True}, {"side": "vc"}):
            args = run.argparse.Namespace(groups="equipment", side="both", changed=False, static=False,
                                          wait_for_armourer=False, wait_for_delivery=False, check_gunshop=False, transport_career=["river"])
            vars(args).update(change)
            with self.subTest(change=change), self.assertRaisesRegex(RuntimeError, "TransportCareer"):
                run.run(args)

    def test_transport_plan_deduplicates_without_switching_sides(self):
        args = run.argparse.Namespace(groups="equipment", side="both", plan=True, inventory=None,
                                      changed=False, static=False, wait_for_armourer=False, wait_for_delivery=False, check_gunshop=False,
                                      transport_career=["river", "air", "river", "service"])
        with patch.object(run, "QA", self.root), patch.object(run, "inventory_path", return_value=self.root), \
                patch.object(run, "signatures", return_value={"equipment":"key"}), \
                patch.object(run, "session") as session, patch("builtins.print") as output:
            self.assertEqual(run.run(args), 0)
            session.assert_not_called()
            self.assertEqual(output.call_args_list[0].args[0], "us")
            self.assertEqual(output.call_args_list[1].args[-1], "river, air, service")
            self.assertEqual(output.call_args_list[2].args[0], "vc")

    def test_additional_equipment_checks_require_a_live_run(self):
        for flag in ("wait_for_armourer", "check_gunshop", "wait_for_delivery"):
            for change in ({"groups": "combat"}, {"changed": True}, {"static": True},
                           *([{"side": "vc"}] if flag == "check_gunshop" else [])):
                args = run.argparse.Namespace(groups="equipment", side="both", changed=False, static=False,
                                              wait_for_armourer=False, wait_for_delivery=False, check_gunshop=False)
                setattr(args, flag, True)
                vars(args).update(change)
                with self.subTest(flag=flag, change=change), self.assertRaisesRegex(RuntimeError, "equipment"):
                    run.run(args)

    def test_field_deployment_cannot_substitute_for_loading(self):
        args = run.argparse.Namespace(game=self.game, wait_for_armourer=False, wait_for_delivery=False)
        for selected, screens, checked, deferred in (
                (["combat"], ["field.deployment","combat.hud"], ["combat"], False),
                (["save","combat"], ["field.deployment","combat.hud"], ["combat"], True),
                (["save","equipment"], ["save.loaded","equipment.tank"], ["save","equipment"], False)):
            with self.subTest(selected=selected), patch.object(lab,"launch",return_value=False), \
                    patch.object(run,"analyze",return_value=dict(screens=screens,diagnostic=[],labels=1,
                                                             errors=[],warnings=[],gaps=[])), \
                    patch.object(run,"validate_session") as validate:
                report = run.session(args,self.root,"us","us",selected,100)
                self.assertEqual(validate.call_args.args[1],checked)
                self.assertEqual(report["groups"],checked)
                self.assertEqual(report["deferred_save"],deferred)
                self.assertFalse(report["seeded"])

    def test_coverage_cache_and_invalidation(self):
        src = self.root / "locale"
        src.mkdir()
        (src/"templates.tsv").write_text("",encoding="utf-8")
        text = src/"text-menu.tsv"
        text.write_text("\t\tTest\tТест\n",encoding="utf-8")
        for name in ("scenes","scene-text","asset-candidates","literals"):
            (self.root/(name+".jsonl")).write_text('{"file":"level0","source":"Test","path":"StartMenu"}\n')
        args = run.argparse.Namespace(inventory=self.root,force_coverage=False)
        with patch.object(run,"QA",self.root/"qa"), patch.object(run,"LOCALE",src):
            first = run.coverage(args,self.root)
            self.assertFalse(first["cached"])
            self.assertTrue(run.coverage(args,self.root)["cached"])
            text.write_text("\t\tTest\tПроверка\n",encoding="utf-8")
            changed = run.coverage(args,self.root)
            self.assertFalse(changed["cached"])
            self.assertNotEqual(first["file"],changed["file"])
            args.force_coverage = True
            self.assertFalse(run.coverage(args,self.root)["cached"])


if __name__=="__main__":
    unittest.main()
