"""Typeset newspaper pages and magazine overlays for the localization plugin."""
import argparse
import csv
import gzip
from datetime import datetime
from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
SLOTS = [*range(24), *range(25, 32), *range(44, 64)]
MONTHS = "января февраля марта апреля мая июня июля августа сентября октября ноября декабря".split()
DAYS = "понедельник вторник среда четверг пятница суббота воскресенье".split()


@lru_cache(None)
def font(size, face="georgiab"):
    return ImageFont.truetype(face + ".ttf", size)


def typeset(issue):
    paper = Image.new("RGB", (512, 512), "white")
    draw = ImageDraw.Draw(paper)

    def line(x, y, text, f, anchor="lt"):
        box = draw.textbbox((x, y), text, font=f, anchor=anchor)
        if min(box) < 0 or max(box) > 512:
            raise ValueError((issue["slot"], text, box))
        draw.text((x, y), text, font=f, anchor=anchor, fill="black")

    def column(x, y, width, end, text, maximum, fill=True):
        for size in range(maximum, 11, -1):
            f = font(size)
            lines = [""]
            for word in text.split():
                candidate = (lines[-1] + " " + word).strip()
                if f.getlength(candidate) > width:
                    lines.append(word)
                else:
                    lines[-1] = candidate
            step = round(size * 1.24)
            if (y + len(lines) * step <= end - (22 if fill else 0) and
                    all(s and f.getbbox(s)[2] <= width for s in lines)):
                break
        else:
            raise ValueError((issue["slot"], text))
        for s in lines:
            line(x, y + size, s, f, "ls")
            y += step
        y += 4
        if fill:
            for i in range((end - y) // 11):
                count = (width - 10 - (i * 37 % (width // 3))) // 42
                line(x, y + i * 11, "Бла-бла. " * count, font(8))
        return y

    date = issue["date"]
    if date == "66":
        stamp = "четверг, 1966"
    else:
        day = datetime.strptime("19" + date, "%Y%m%d")
        # The May 18 issue prints Monday even though it was a Thursday.
        weekday = "понедельник" if date == "670518" else DAYS[day.weekday()]
        stamp = f"{weekday}, {day.day} {MONTHS[day.month-1]} {day.year}"
    slot = int(issue["slot"])
    price = 10 if slot < 30 else 12 if slot < 62 else 14
    line(256, 12, "Кансотская хроника", font(41), "mt")
    line(256, 58, "K A N S O T A    C H R O N I C L E", font(9, "arialbd"), "mt")
    for y in (71, 89, 304, 487, 503):
        draw.line((14, y, 498, y), "black", 2)
    line(16, 76, "Т. 1637  № 3", font(10, "arialbd"))
    line(256, 76, ("Кансота-Сити, " + stamp).upper(), font(10, "arialbd"), "mt")
    line(496, 76, f"{price} ЦЕНТОВ", font(10, "arialbd"), "rt")
    lead = issue["lead"]
    if lead == "-":
        column(16, 97, 480, 297, issue["title"], 37)
    else:
        y = column(16, 97, 480, 212, issue["title"], 34, False)
        column(16, y, 480, 295, lead, 17)
    draw.line((255, 305, 255, 487), "black", 2)
    column(16, 313, 230, 480, issue["left"], 18)
    column(266, 313, 230, 480, issue["right"], 18)
    line(496, 491, "СТР. 1", font(10, "arialbd"), "rt")
    return paper


def magazine(issue):
    slot = int(issue["slot"])
    page = Image.new("RGBA", (512, 512))
    draw = ImageDraw.Draw(page)

    def label(text, box, color, size, face="arialbd"):
        x, y, w, h = box
        while size >= 12:
            f = font(size, face)
            l, t, r, b = draw.textbbox((0, 0), text, font=f)
            if r - l <= w and b - t <= h:
                draw.text((x + (w-r+l)//2-l, y + (h-b+t)//2-t), text, font=f, fill=color)
                return
            size -= 1
        raise ValueError((slot, text))

    draw.rectangle((212, 0, 511, 85), "#" + issue["background"])
    extra = issue["extra"]
    label(issue["title"], (216, 6, 290, 28), "#" + issue["ink"], 25, "arialbi")
    label(issue["subtitle"], (216, 35, 290, 23 if extra else 40), "#" + issue["accent"], 21, "arialbi")
    if extra:
        label(extra, (214, 59, 296, 23), "#" + issue["accent"], 16)
    x = 162 if slot == 43 else 316
    draw.rectangle((x, 427, x+187, 470), "black")
    for n in (1, 2):
        label(issue[f"box{n}"], (x+3, 410+n*20, 182, 18), "white", 17)
    date = datetime.strptime(issue["date"], "%y%m%d")
    draw.rectangle((344, 479, 511, 511), "black")
    label(f"{date.day} {MONTHS[date.month-1]} {date.year}", (347, 480, 161, 30), "white", 17)
    return page


def build(out):
    with (ROOT / "locale/ru/newspapers/issues.tsv").open(encoding="utf-8") as f:
        issues = list(csv.DictReader(f, delimiter="\t"))
    if [int(row["slot"]) for row in issues] != SLOTS:
        raise ValueError("Неверный список полос")
    out.mkdir(parents=True, exist_ok=True)
    for issue in issues:
        page = typeset(issue).convert("L").transpose(Image.Transpose.FLIP_TOP_BOTTOM)
        path = out / f'{int(issue["slot"]):02}.gray.gz'
        path.write_bytes(gzip.compress(page.tobytes(), mtime=0))


    with (ROOT / "locale/ru/newspapers/magazines.tsv").open(encoding="utf-8") as f:
        covers = list(csv.DictReader(f, delimiter="\t"))
    if [int(row["slot"]) for row in covers] != sorted(set(range(64)) - set(SLOTS)):
        raise ValueError("Неверный список журналов")
    for issue in covers:
        layer = magazine(issue).transpose(Image.Transpose.FLIP_TOP_BOTTOM)
        path = out / f'{int(issue["slot"]):02}.rgba.gz'
        path.write_bytes(gzip.compress(layer.tobytes(), mtime=0))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path)
    build(parser.parse_args().out)
