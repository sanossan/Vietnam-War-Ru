"""Plan groups and reuse evidence only for matching inputs and an intact report."""
import hashlib
from lab import HERE, LOCALE, QA, ROOT, check, sha

GROUPS = ("menu", "career", "slots", "guide", "save", "player", "combat", "equipment", "world", "missions", "hud")
FIELD = set(GROUPS[4:])
# Focused reruns are a development aid. Cross-cutting files invalidate every group.
SCOPE = {
    "text-missions": FIELD,
    "text-mission-targets": FIELD,
    "text-mission-parts": FIELD,
    "text-operations": FIELD,
    "text-radio": FIELD | {"menu","guide"},
    "text-vehicles": FIELD | {"guide","career"},
    "text-construction": FIELD | {"guide"},
    "text-trade": FIELD | {"guide"},
    "text-equipment": FIELD | {"guide","career"},
    "text-notifications": FIELD | {"guide"},
    "text-objectives": FIELD | {"guide"},
    "text-guide": {"guide","career","player"},
    "text-tips": FIELD,
    "statistics": FIELD | {"menu"},
}


def groups(names):
    names = set(names)
    check(names and names <= set(GROUPS) | {"all"}, "Неизвестная группа")
    return [g for g in GROUPS if g in names or "all" in names]


def signatures():
    files = [*sorted((ROOT/"src/VietnamWar.Ru").glob("*.cs*")), ROOT/"package/build.json",
             ROOT/"tools/Build-Plugin.ps1", ROOT/"tools/ReleaseVersion.ps1", ROOT/"tools/Coverage.py",
             *sorted(HERE.glob("*.py")), *sorted(HERE.glob("*.ps1")), *sorted(HERE.glob("*.cs")),
             *sorted(LOCALE.glob("*.tsv"))]
    files = [p for p in files if not p.name.startswith("test_")]
    fingerprints = {p: sha(p) for p in files}
    if (QA/"lab.json").is_file():
        fingerprints[QA/"lab.json"] = sha(QA/"lab.json")
    result = {}
    for g in GROUPS:
        h = hashlib.sha256()
        for p, digest in fingerprints.items():
            if p.parent == LOCALE and g not in SCOPE.get(p.stem, GROUPS):
                continue
            if p.name == "Guide.cs" and g != "guide":
                continue
            if p.name == "Menu.cs" and g not in {"menu","career","slots"}:
                continue
            if p.name == "World.cs" and g not in FIELD:
                continue
            h.update(p.name.encode() + digest.encode())
        result[g] = h.hexdigest()
    return result


def plan(selected, side, history, keys, changed, base=QA):
    pending, prior = [], {}
    for g in selected:
        cached = history.get(side, {}).get(g)
        if changed and cached and cached.get("key") == keys[g]:
            proof = base / "runs" / cached["run"] / "results.json"
            if (proof.is_file() and proof.with_name("report.md").is_file()
                    and sha(proof) == cached["sha256"]):
                prior[g] = cached["run"]
                continue
        pending.append(g)
    return pending, prior


def remember(history, side, pending, keys, report, ok):
    entries = history.setdefault(side, {})
    for g in pending:
        entries.pop(g, None)
        if ok:
            entries[g] = {"key":keys[g],"sha256":sha(report),"run":report.parent.name}


def validate_session(result, selected, log, version, expected_count):
    for line in log.splitlines():
        if line.startswith("[Error") or line.startswith("[Fatal"):
            result["errors"].append(line)
    if f"русский язык {version}]" not in log or f"ru: {expected_count} строк." not in log:
        result["errors"].append("Версия или число строк загруженного плагина не совпадает с исходниками")
    seen = result["screens"] + result["diagnostic"]
    for group in selected:
        if not any(k.startswith(group+".") for k in seen):
            result["errors"].append("Нет ни одного проверенного экрана группы " + group)
