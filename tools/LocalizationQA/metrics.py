"""Проверка событий Unity по одному кадру за раз, без запуска игры."""

import json
import math
from pathlib import Path
import re


_TAGS = re.compile(r"</?(?:b|i|size|color|material|quad)(?:[ =][^>]*)?/?>", re.I)
_NAMES = {"Vietnam War", "Vietnam War (Alpha)", "Thorium Game Lab"}


def _text(row, key):
    value = row.get(key)
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"нет текста в поле {key}")
    return value


def _label(row):
    path = _text(row, "path")
    value = _text(row, "value")
    for key in ("shown", "full", "lines"):
        if type(row.get(key)) is not int or row[key] < 0:
            raise ValueError(f"{path} — неверное поле {key}")
    if not isinstance(row.get("cyrillic"), bool):
        raise ValueError(f"{path} — нет результата проверки кириллицы")
    box = row.get("box", False)
    if box is not None and not (
        isinstance(box, list) and len(box) == 4
        and all(type(n) in (float, int) and math.isfinite(n) for n in box)
        and box[0] <= box[2] and box[1] <= box[3]
    ):
        raise ValueError(f"{path} — неверные границы текста")
    plain = " ".join(_TAGS.sub("", value).split())
    sample = plain if len(plain) <= 56 else plain[:55] + "…"
    return plain, f"{path} «{sample}»"


def _inspect(frame, labels, errors, warnings):
    """shown и full измерены одним шрифтом. Размер исходной строки может включать теги."""
    rectangles = []
    card = any("/CorpsInfoMain/" in row["path"] for row, _, _ in labels)
    for row, plain, name in labels:
        shown, full = row["shown"], row["full"]
        if shown != full or (plain and (not shown or not row["lines"])):
            errors[f"{frame} — показано {shown}/{full} знаков, строк {row['lines']} — {name}"] = None
        if not row["cyrillic"]:
            errors[f"{frame} — отсутствуют глифы кириллицы — {name}"] = None
        if plain not in _NAMES and re.search("[A-Za-z]{2}", plain) and not re.search("[А-Яа-яЁё]", plain):
            warnings[f"{frame} — латиница — {name}"] = None

        # Подложка карточки и отдельная тень не образуют новую пару соседних надписей.
        if "TextShadow" in row["path"] or (card and "/ArmyBranchSelectMenuOn/" in row["path"]):
            continue
        box = row["box"]
        if not box or box[0] == box[2] or box[1] == box[3]:
            if shown:
                warnings[f"{frame} — нет геометрии текста — {name}"] = None
            continue
        left, bottom, right, top = box
        if left < -1 or bottom < -1 or right > 1921 or top > 1081:
            warnings[f"{frame} — выход за экран — {name}"] = None
        rectangles.append((left, bottom, right, top, name))

    # Сравниваем только соседей по X в пределах одного Inspect, даже если id повторяется.
    active = []
    for left, bottom, right, top, name in sorted(rectangles):
        active = [old for old in active if old[0] > left + 1]
        for x, y, ymax, other in active:
            dx = min(right, x) - left
            dy = min(top, ymax) - max(bottom, y)
            if min(dx, dy) > 1:
                warnings[f"{frame} — пересечение {dx:.1f}×{dy:.1f} px — {other} и {name}"] = None
        active.append((right, bottom, top, name))


def analyze(path):
    """Сохраняет частичные результаты при сбое игры. Успех требует завершающего done."""
    errors, warnings, gaps = {}, {}, {}
    screens, diagnostic = {}, {}
    frame = None
    labels = []
    count = 0
    done = False

    def finish_frame():
        if frame is None:
            return
        key, is_diagnostic = frame
        caption = f"{key} (диагностика)" if is_diagnostic else key
        if not labels:
            gaps[f"{caption} — нет надписей для проверки"] = None
            return
        (diagnostic if is_diagnostic else screens)[key] = None
        _inspect(caption, labels, errors, warnings)
        labels.clear()

    try:
        with Path(path).open("rb") as source:
            for number, line in enumerate(source, 1):
                if not line.strip():
                    continue
                if done:
                    errors["После done найдены дополнительные события"] = None
                    break
                try:
                    row = json.loads(line.decode("utf-8-sig"))
                    if not isinstance(row, dict):
                        raise ValueError("ожидался объект JSON")
                    kind = _text(row, "type")
                    if kind == "screen":
                        finish_frame()
                        frame = None
                        key = _text(row, "id")
                        if not isinstance(row.get("diagnostic"), bool):
                            raise ValueError(f"{key} — нет признака диагностики")
                        if (row.get("width"), row.get("height")) != (1920, 1080):
                            errors[f"{key} — разрешение {row.get('width')}×{row.get('height')}, требуется 1920×1080"] = None
                            break
                        frame = (key, row["diagnostic"])
                    elif kind == "label":
                        if frame is None:
                            raise ValueError("надпись вне экрана")
                        labels.append((row, *_label(row)))
                        count += 1
                    elif kind in ("error", "gap", "note"):
                        message = _text(row, "message").strip()
                        if kind == "error":
                            errors[message] = None
                        elif kind == "gap":
                            gaps[message] = None
                    elif kind == "done":
                        done = True
                    else:
                        raise ValueError(f"неизвестное событие {kind}")
                except (ValueError, OverflowError, RecursionError) as exc:
                    errors[f"Строка {number} — {exc}"] = None
    except OSError as exc:
        errors[f"Не удалось прочитать журнал — {exc}"] = None
    finish_frame()
    if not done:
        errors["Нет завершающего события done"] = None
    if not count and not gaps and not errors:
        errors["Нет экранов для проверки"] = None
    return {
        "errors": list(errors), "warnings": list(warnings), "gaps": list(gaps),
        "screens": list(screens), "diagnostic": list(diagnostic), "labels": count,
    }
