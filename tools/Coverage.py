import argparse
from collections import Counter
import json
from pathlib import Path
import re


def input_rows(path):
    with path.open(encoding="utf-8-sig") as source:
        for line in source:
            yield json.loads(line)


def tsv(path):
    with path.open(encoding="utf-8-sig") as source:
        for line in source:
            line = line.rstrip("\r\n")
            if line and not line.startswith("#"):
                yield [column.replace(r"\n", "\n") for column in line.split("\t")]


def normalize(text):
    return text.replace("\r\n", "\n").replace("\r", "\n").strip()


def inspect_text(row, scene, exact, patterns):
    source = normalize(row["source"])
    name = row.get("name") or ""
    if any(key in exact for key in ((scene, name, source), (scene, "", source), ("", name, source), ("", "", source))):
        return "translated"
    if any(pattern.fullmatch(source) for pattern in patterns):
        return "template"
    if not re.search(r"[A-Za-z]{2}|[А-Яа-яЁё]{2}", source):
        return "symbol-or-number"
    if re.fullmatch(r"(?:blah|x|i|\s)+", source, re.IGNORECASE):
        return "placeholder"
    return "needs-review"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("inventory", type=Path)
    parser.add_argument("locale", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()

    scenes = {row["file"]: Path(row["path"]).stem for row in input_rows(args.inventory / "scenes.jsonl")}
    exact = {}
    for file in sorted(args.locale.glob("text*.tsv")):
        for row in tsv(file):
            scene, label = row[:2] if len(row) == 4 else ("", "")
            key = (scene, label, normalize(row[-2]))
            if key in exact and exact[key] != row[-1]:
                raise ValueError(f"Conflicting translation {key} in {file}")
            exact[key] = row[-1]
    patterns = [re.compile(row[0]) for row in tsv(args.locale / "templates.tsv")]

    counts = Counter()
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("w", encoding="utf-8") as output:
        def write(row, kind, status):
            counts[kind, status] += 1
            output.write(json.dumps({"kind": kind, "status": status, **row}, ensure_ascii=False) + "\n")

        for name in ("scene-text", "literals", "asset-candidates"):
            for source in input_rows(args.inventory / f"{name}.jsonl"):
                scene = scenes.get(source.get("file"), "")
                status = inspect_text(source, scene, exact, patterns)
                write({"scene": scene, **source}, name, status)

    print(f"Exact entries: {len(exact)}, templates: {len(patterns)}")
    for (kind, status), count in sorted(counts.items()):
        print(kind, status, count)


if __name__ == "__main__":
    main()
