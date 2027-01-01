"""Run from Check-Localization.ps1. No changes to the Steam installation."""
import argparse
from contextlib import contextmanager
from datetime import datetime
import hashlib
from pathlib import Path
import re
import subprocess
import sys
import time
import traceback

import lab
from lab import BUILD, GAME, LOCALE, QA, ROOT, check, load, sha, write_json
from metrics import analyze
from planner import groups, plan, remember, signatures, validate_session


@contextmanager
def exclusive():
    import msvcrt
    lab.local_dir(QA)
    QA.mkdir(exist_ok=True, parents=True)
    with (QA/"qa.lock").open("a+b") as lock:
        lock.seek(0)
        try:
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        except OSError as e:
            raise RuntimeError("Уже выполняется проверка этой сборки") from e
        try:
            yield
        finally:
            lock.seek(0)
            msvcrt.locking(lock.fileno(), msvcrt.LK_UNLCK, 1)


def inventory_path(custom):
    if custom:
        return custom.resolve()
    target = ROOT/".work"/("inventory-"+BUILD)
    legacy = ROOT/".work/update-dec27/inventory"
    if not target.exists() and BUILD == "27441620" and legacy.is_dir():
        return legacy
    return target


def coverage(args, folder):
    inventory = inventory_path(args.inventory)
    if not inventory.is_dir():
        check(args.inventory is None, f"Нет инвентаря {inventory}")
        source = lab.steam_game(args.game)
        subprocess.run(["dotnet","run","--project", ROOT/"tools/Inventory/Inventory.csproj",
                        "--",source,inventory], check=True)
    script = ROOT/"tools/Coverage.py"
    files = [script, *sorted(LOCALE.glob("*.tsv"))]
    for name in ("scenes","scene-text","asset-candidates","literals"):
        path = inventory/(name+".jsonl")
        check(path.stat().st_size, f"Пустой инвентарь {path}")
        files.append(path)
    key = hashlib.sha256("".join(p.name+sha(p) for p in files).encode()).hexdigest()
    dest = QA/"coverage"/key
    dest.mkdir(parents=True, exist_ok=True)
    summary = dest/"coverage.txt"
    data = dest/"coverage.jsonl"
    cached = not args.force_coverage and data.is_file() and summary.is_file()
    if not cached:
        output = subprocess.check_output([sys.executable,"-B",script,inventory,LOCALE,dest/"pending.jsonl"],
                                         text=True,encoding="utf-8")
        (dest/"pending.jsonl").replace(data)
        summary.write_text(output,encoding="utf-8")
    text = summary.read_text(encoding="utf-8")
    count = int(re.search(r"Exact entries: (\d+)",text)[1])
    (folder/"coverage.txt").write_text(text,encoding="utf-8")
    print(text.splitlines()[0], "кэш" if cached else "пересчитано", flush=True)
    return dict(inventory=str(inventory),file=str(data),cached=cached,entries=count,summary=text.splitlines()[0])


def session(args, folder, tag, side, requested, count):
    start = time.monotonic()
    failure = None
    seeded = False
    try:
        seeded = lab.launch(args.game, folder, tag, side, requested,
                            wait_for_armourer=args.wait_for_armourer, wait_for_delivery=args.wait_for_delivery)
    except Exception as exc:
        failure = str(exc)
    result = analyze(folder/(tag+".jsonl"))
    if failure:
        result["errors"].append(failure)
    plugin = folder/(tag+"-plugin.log")
    version = re.search(r'Current = "([^"]+)"',(ROOT/"src/VietnamWar.Ru/ReleaseVersion.cs").read_text(encoding="utf-8-sig"))[1]
    # A new field campaign does not prove that the older QA save can be loaded.
    deferred_save = "field.deployment" in result["screens"] and "save" in requested
    checked = [g for g in requested if g != "save" or not deferred_save]
    validate_session(result, checked, plugin.read_text(encoding="utf-8-sig",errors="replace") if plugin.exists() else "", version, count)
    unity = folder/(tag+"-unity.log")
    if unity.is_file():
        text = unity.read_text(encoding="utf-8-sig",errors="replace")
        for marker in ("FMOD Error", "NullReferenceException", "MissingReferenceException","OutOfMemoryException"):
            if marker in text:
                result["warnings"].append(f"Unity — {marker} ({text.count(marker)})")
    result.update(tag=tag,side=side,groups=checked,seeded=seeded,deferred_save=deferred_save,seconds=round(time.monotonic()-start,1))
    print(f"{tag}: {result['seconds']} с, надписей {result['labels']}, ошибок {len(result['errors'])}, "
          f"предупреждений {len(result['warnings'])}, пропусков {len(result['gaps'])}",flush=True)
    for problem in result["errors"][:3]:
        print(problem,flush=True)
    return result


def summarize(data):
    lines = [f"# Проверка перевода · {BUILD}", "", f"Время работы — {data['seconds']} с. Запусков игры — {len(data['sessions'])}.", ""]
    if data.get("failure"):
        lines += ["**Сбой проверки**", "", data["failure"], ""]
    if "coverage" in data:
        info = data["coverage"]
        lines += [info["summary"], "", "Инвентарь — "+info["inventory"], "","Отчёт покрытия — "+info["file"], ""]
    if data.get("static"):
        lines += ["Только статическая проверка. Игра не запускалась.", ""]
    for side, history in data["prior"].items():
        if history:
            lines += [f"### Ранее проверено · {side}", "",
                      "Сценарии не повторялись. Предупреждения и ограничения остаются в исходном отчёте.", ""]
            for source in sorted(set(history.values())):
                names = ", ".join(g for g,k in history.items() if k==source)
                lines.append(f"- {names} — [{source}](../{source}/report.md)")
            lines.append("")
    for r in data["sessions"]:
        name = "США" if r["side"] == "us" else "Вьетконг"
        if r["tag"].endswith("-restart"):
            name += " после перезапуска"
        lines += [f"## {name} · {r['seconds']} с", "",
                  f"Надписей — {r['labels']}. Ошибок — {len(r['errors'])}. Предупреждений — {len(r['warnings'])}. "
                  f"Открытых вопросов — {len(r['gaps'])}.","",
                  f"Игровых проверок — {len(r['screens'])}. Диагностических — {len(r['diagnostic'])}.",
                  "", f"[Метрики]({r['tag']}.jsonl) · [Плагин]({r['tag']}-plugin.log) · [Unity]({r['tag']}-unity.log)", ""]
        for key,title in (("errors","Ошибки"), ("gaps","Осталось проверить"), ("warnings","Требуют просмотра"),
                          ("screens","Игровые действия"), ("diagnostic","Диагностика")):
            if not r[key]:
                continue
            lines += ["### "+title, ""]
            if key in ("screens","diagnostic"):
                lines.append(", ".join(r[key]))
            elif key=="warnings":
                merged = {}
                for row in r[key]:
                    screen,_,message = row.partition(" — ")
                    merged.setdefault(message or row,[]).append(screen)
                for message,where in merged.items():
                    count = f" и ещё {len(where)-1}" if len(where)>1 else ""
                    lines.append(f"- {where[0]}{count} — {message}")
            else:
                lines += ["- "+m.replace("\n"," ") for m in r[key]]
            lines.append("")
    lines.append("Диагностика и результаты отдельных сценариев не меняют статусы разделов автоматически.")
    return "\n".join(lines)+"\n"


def run(args):
    chosen = groups(args.groups.lower().split(","))
    if args.wait_for_armourer:
        check("equipment" in chosen and not args.static and not args.changed,
              "Для -WaitForArmourer нужна группа equipment без -StaticOnly и -Changed.")
    if args.wait_for_delivery:
        check("equipment" in chosen and not args.static and not args.changed,
              "Для -WaitForDelivery нужна группа equipment без -StaticOnly и -Changed.")
    if args.check_gunshop:
        check("equipment" in chosen and args.side != "vc" and not args.static and not args.changed,
              "Для -CheckGunshop нужна группа equipment за США без -StaticOnly и -Changed.")
    careers = list(dict.fromkeys(args.transport_career))
    if careers:
        check("equipment" in chosen and args.side != "vc" and not args.static and not args.changed,
              "Для -TransportCareer нужна группа equipment за США без -StaticOnly и -Changed.")
    sides = ["us","vc"] if args.side=="both" else [args.side]
    start = time.monotonic()
    store = QA/"history.json"
    history = load(store) if store.is_file() else {}
    keys = signatures()
    plans = {s:plan(chosen,s,history,keys,args.changed) for s in sides}
    if args.plan:
        for side,(pending,prior) in plans.items():
            print(side, "запустить", ", ".join(pending) or "—", "ранее", ", ".join(prior) or "—")
            if args.wait_for_delivery:
                print("После строительства базы — проверка доставки вертолёта и машины")
            if side == "us" and careers:
                print("Дополнительные карьеры США —", ", ".join(careers))
        print("Инвентарь",inventory_path(args.inventory))
        return 0
    folder = QA/"runs"/datetime.now().strftime("%Y%m%d-%H%M%S-%f")
    lab.local_dir(folder)
    folder.mkdir(parents=True)
    print("Каталог",folder,flush=True)
    data = dict(build=BUILD,static=args.static,requested=chosen,sessions=[],prior={})
    report = folder/"results.json"
    try:
        data["coverage"] = coverage(args,folder)
        if not args.static:
            if args.changed:
                # Never reuse results after a Steam update or loss of the lab.
                lab.steam_game(args.game)
                if not GAME.is_dir():
                    plans = {s:(chosen,{}) for s in sides}
            if any(todo for todo,_ in plans.values()):
                lab.ensure_idle()
                lab.prepare(args.game,args.runtime)
                lab.sync_locale()
                data["rebuilt"] = lab.compile_modules(folder)
                keys = signatures()
                plans = {s:plan(chosen,s,history,keys,args.changed) for s in sides}
            for side,(pending,prior) in plans.items():
                data["prior"][side] = prior
                if not pending:
                    print(side,"нет изменений, повтор не нужен")
                    continue
                remember(history,side,pending,keys,report,False)
                write_json(store,history)
                first = session(args,folder,side,side,pending,data["coverage"]["entries"])
                data["sessions"].append(first)
                if (first["seeded"] or first["deferred_save"]) and not first["errors"]:
                    # An in-process UI sample cannot prove persistence across restarts.
                    data["sessions"].append(session(args,folder,side+"-restart",side,["save"],data["coverage"]["entries"]))
                if first["errors"] and not first["screens"]:
                    raise RuntimeError("Сбой до первой проверки экрана, дальнейшие запуски остановлены")
                if side == "us":
                    for career in careers:
                        if any(s["errors"] for s in data["sessions"]):
                            break
                        data["sessions"].append(session(args,folder,"us-"+career,side,[career],data["coverage"]["entries"]))
                if args.check_gunshop and side == "us" and not any(s["errors"] for s in data["sessions"]):
                    data["sessions"].append(session(args,folder,"us-gunshop",side,["gunshop"],data["coverage"]["entries"]))
            check(signatures()==keys, "Во время прогона изменились исходники. Повторите затронутые группы.")
    except BaseException as exc:
        data["failure"] = str(exc) or type(exc).__name__
        traceback.print_exc()
    data["seconds"] = round(time.monotonic()-start,1)
    write_json(report,data)
    (folder/"report.md").write_text(summarize(data),encoding="utf-8")
    print("Отчёт",folder/"report.md",flush=True)
    if data.get("failure"):
        return 1
    if not args.static:
        for side,(pending,_) in plans.items():
            ok = not any(r["errors"] for r in data["sessions"] if r["side"]==side)
            remember(history,side,pending,keys,report,ok)
        write_json(store,history)
    return int(any(r["errors"] for r in data["sessions"]))


if __name__=="__main__":
    for stream in (sys.stdout, sys.stderr):
        if not stream.isatty():
            stream.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser()
    parser.add_argument("--groups",default="all")
    parser.add_argument("--game",type=Path,required=True)
    parser.add_argument("--runtime",type=Path,default=ROOT/".work/review-dec29/game")
    parser.add_argument("--inventory",type=Path)
    parser.add_argument("--side",choices=("us","vc","both"),default="both")
    parser.add_argument("--changed",action="store_true")
    parser.add_argument("--force-coverage",action="store_true")
    parser.add_argument("--wait-for-armourer",action="store_true")
    parser.add_argument("--wait-for-delivery",action="store_true")
    parser.add_argument("--check-gunshop",action="store_true")
    parser.add_argument("--transport-career",action="append",choices=("river","air","service"),default=[])
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--plan",action="store_true")
    mode.add_argument("--static",action="store_true")
    args = parser.parse_args()
    if args.plan:
        sys.exit(run(args))
    with exclusive():
        sys.exit(run(args))
