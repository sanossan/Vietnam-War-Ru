import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

if __package__:
    from .metrics import analyze
else:
    from metrics import analyze


SCREEN = dict(type="screen", id="menu.graphics", width=1920, height=1080, diagnostic=False)
LABEL = dict(type="label", path="Canvas/FrameRate", value="Без лимита (120)",
             shown=16, full=16, lines=2, cyrillic=True, box=[563, 195, 840, 292])
DONE = dict(type="done")


class MetricsTest(unittest.TestCase):
    def setUp(self):
        directory = TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.path = Path(directory.name) / "метрики.jsonl"

    def check(self, *rows):
        self.path.write_text("\n".join(json.dumps(row, ensure_ascii=False) for row in rows),
                             encoding="utf-8-sig")
        result = analyze(self.path)
        json.dumps(result, allow_nan=False)
        return result

    def test_real_and_diagnostic_frames_are_separate(self):
        result = self.check(SCREEN, LABEL, SCREEN, LABEL, dict(SCREEN, diagnostic=True),
                            LABEL, dict(type="note", message="готово"), DONE)
        self.assertEqual(result["screens"], ["menu.graphics"])
        self.assertEqual(result["diagnostic"], ["menu.graphics"])
        self.assertEqual(result["labels"], 3)
        self.assertFalse(result["errors"] or result["gaps"] or result["warnings"])

    def test_clipped_value_has_context_and_is_deduplicated(self):
        old = dict(LABEL, value="Без ограничения (120)", shown=15, full=21)
        result = self.check(SCREEN, old, SCREEN, old, DONE)
        self.assertEqual(len(result["errors"]), 1)
        for token in ("15/21", SCREEN["id"], LABEL["path"], old["value"]):
            self.assertIn(token, result["errors"][0])

    def test_missing_glyph_and_invisible_text_are_errors(self):
        for field in (dict(cyrillic=False), dict(shown=0, full=0), dict(lines=0)):
            with self.subTest(field=field):
                result = self.check(SCREEN, dict(LABEL, **field), DONE)
                self.assertEqual(len(result["errors"]), 1)

    def test_intersection_and_corrected_ram_notice(self):
        title = dict(LABEL, path="NoRegionUnloadText", value="Выгрузка регионов",
                     box=[49, 382, 415, 422])
        note = dict(LABEL, path="RAM", value="От 32 ГБ ОЗУ!", box=[48.5, 363, 259.5, 385])
        result = self.check(SCREEN, title, note, DONE)
        self.assertFalse(result["errors"])
        self.assertEqual(len(result["warnings"]), 1)
        self.assertIn("210.5×3.0", result["warnings"][0])
        self.assertFalse(self.check(SCREEN, title, dict(note, box=[48.5, 355, 259.5, 377]), DONE)["warnings"])

    def test_shadow_and_inactive_background(self):
        result = self.check(SCREEN, dict(LABEL, path="Canvas/CorpsInfoMain/Text"),
                            dict(LABEL, path="Canvas/CorpsInfoMain/TextShadow"),
                            dict(LABEL, path="Canvas/ArmyBranchSelectMenuOn/Text"), DONE)
        self.assertFalse(result["warnings"])

    def test_one_pixel_tolerance(self):
        result = self.check(SCREEN, dict(LABEL, box=[-1, 0, 100, 1081]),
                            dict(LABEL, box=[99, 0, 1921, 100]), DONE)
        self.assertFalse(result["warnings"])

    def test_geometry_and_latin_are_advisory(self):
        result = self.check(SCREEN, dict(LABEL, value="<b>Continue</b>", box=[10, 0, 1930, 20]),
                            dict(LABEL, box=None), DONE)
        self.assertEqual(len(result["warnings"]), 3)
        self.assertFalse(result["errors"])

    def test_markup_and_game_title_are_not_latin_warnings(self):
        for value in ("<color=#cc0022>120</color>", "Vietnam War", "Thorium Game Lab", "Ёж", "M16 и M4"):
            with self.subTest(value=value):
                self.assertFalse(self.check(SCREEN, dict(LABEL, value=value), DONE)["warnings"])

    def test_wrong_resolution_is_never_counted(self):
        result = self.check(dict(SCREEN, width=1280, height=720), LABEL, DONE)
        self.assertIn("1280×720", result["errors"][0])
        self.assertFalse(result["screens"] or result["labels"])

    def test_empty_frame_and_explicit_gaps(self):
        gap = dict(type="gap", message="Нет задания")
        result = self.check(SCREEN, gap, gap, DONE)
        self.assertEqual(len(result["gaps"]), 2)
        self.assertFalse(result["screens"])
        self.assertEqual(result["gaps"].count(gap["message"]), 1)

    def test_errors_propagate(self):
        result = self.check(SCREEN, LABEL, dict(type="error", message="Ошибка Unity"), DONE)
        self.assertEqual(result["errors"], ["Ошибка Unity"])

    def test_incomplete_or_concatenated_logs_are_rejected(self):
        self.assertTrue(analyze(self.path)["errors"])
        for rows in ((), (DONE,), (LABEL, DONE), (SCREEN, LABEL), (SCREEN, LABEL, DONE, DONE)):
            with self.subTest(rows=rows):
                self.assertTrue(self.check(*rows)["errors"])

    def test_corrupted_tail_preserves_earlier_results(self):
        self.check(SCREEN, LABEL)
        with self.path.open("ab") as log:
            log.write(b'\n{"type":"label","path":"\xd0')
        result = analyze(self.path)
        self.assertEqual(result["labels"], 1)
        self.assertIn("Строка 3", result["errors"][0])
        self.assertIn("done", result["errors"][-1])

    def test_bad_field_types_and_bounds(self):
        for bad in (None, [], {}, {"type": "unknown"}, dict(LABEL, cyrillic=1),
                    dict(LABEL, path=""), dict(LABEL, shown=True), dict(LABEL, full=-1),
                    dict(LABEL, box=[]), dict(LABEL, box=[0, 3, 5, 1]),
                    dict(LABEL, box=[0, 0, "20", 20]), dict(LABEL, box=[0, 0, 1, float("inf")])):
            with self.subTest(bad=bad):
                result = self.check(SCREEN, bad, DONE)
                self.assertTrue(result["errors"])
                self.assertEqual(result["labels"], 0)


if __name__ == "__main__":
    unittest.main()
