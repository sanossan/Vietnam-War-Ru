"""Typeset the Update 63 newspaper pages and build a separate Unity resource."""
import argparse
import csv
import hashlib
import io
from datetime import datetime
from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
SOURCE = "1ef6651c01509322f6ca231b88219bbb738e2c210a7749eef5d049c7dc29b5f6"
OFFSET = 0x6D2D8F8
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


def build(game, out):
    asset = game / "Vietnam War_Data/sharedassets298.assets.resS"
    data = bytearray(asset.read_bytes())
    if hashlib.sha256(data).hexdigest() != SOURCE:
        raise ValueError("Нужен оригинальный ресурс Update 63 (27441620)")
    with (ROOT / "locale/ru/newspapers/issues.tsv").open(encoding="utf-8") as f:
        issues = list(csv.DictReader(f, delimiter="\t"))
    if [int(row["slot"]) for row in issues] != SLOTS:
        raise ValueError("Неверный список полос")
    out.mkdir(parents=True, exist_ok=True)
    for issue in issues:
        n = int(issue["slot"])
        page = typeset(issue).transpose(Image.Transpose.FLIP_TOP_BOTTOM)
        stream = io.BytesIO()
        page.save(stream, "DDS", pixel_format="DXT1")
        blocks = stream.getvalue()[128:]
        if len(blocks) != 128 * 1024:
            raise ValueError("Ожидался BC1")
        # Unity stores the bottom row first. Each BC1 block covers 4 × 4 pixels.
        start = OFFSET + (7 - n // 8) * 128 * 8192 + n % 8 * 1024
        for r in range(128):
            p = start + r * 8192
            data[p:p+1024] = blocks[r*1024:(r+1)*1024]
    atlas = Image.frombytes("RGBA", (4096, 4096), bytes(data[OFFSET:OFFSET+8388608]),
                            "bcn", 1).transpose(Image.Transpose.FLIP_TOP_BOTTOM)
    for n in SLOTS:
        x, y = n % 8 * 512, n // 8 * 512
        atlas.crop((x, y, x+512, y+512)).save(out / f"{n:02}.png")
    with (out / asset.name).open("xb") as f:
        f.write(data)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path)
    parser.add_argument("out", type=Path)
    args = parser.parse_args()
    build(args.game, args.out)
