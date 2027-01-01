"""Build-scoped sandbox for Vietnam War localization checks (Windows, Update 63)."""
from pathlib import Path
import hashlib
import json
import os
import re
import shutil
import subprocess
import uuid

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
CONFIG = json.loads((ROOT / "package/build.json").read_text(encoding="utf-8-sig"))
BUILD = str(CONFIG["testedSteamBuild"])
APP = str(CONFIG["steamApp"])
QA = ROOT / ".work/qa" / BUILD
GAME = QA / "game"
PLUGIN = GAME / "BepInEx/plugins/VietnamWar.Ru"
LOCALE = ROOT / "locale/ru"
PROFILE = ("VietnamRuAutoQ", "RuQ" + BUILD)
DATA = "Vietnam War_Data"
GM = DATA + "/globalgamemanagers"
INFO = DATA + "/app.info"
PROOF = [*CONFIG["requiredFiles"], "Vietnam War.exe", DATA + "/level295"]
RUNTIME = ("BepInEx/core", "BepInEx/interop", "BepInEx/unity-libs", "dotnet")


def check(ok, message):
    if not ok:
        raise RuntimeError(message)


def sha(path):
    h = hashlib.sha256()
    with Path(path).open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def write_json(path, value):
    tmp = path.with_suffix(".tmp")
    tmp.write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding="utf-8")
    tmp.replace(path)


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def local_dir(path):
    check(path.resolve().is_relative_to(ROOT / ".work"), f"Путь за пределами .work: {path}")
    check(path.absolute() == path.resolve(), f"Обнаружена ссылка: {path}")


def steam_game(path):
    path = path.resolve()
    manifest = path.parents[1] / f"appmanifest_{APP}.acf"
    fields = dict(re.findall(r'"([^"]+)"\s+"([^"]*)"', manifest.read_text(encoding="utf-8")))
    check(fields.get("appid") == APP and fields.get("buildid") == BUILD
          and fields.get("StateFlags") == "4" and fields.get("installdir") == path.name
          and path.parent.name == "common", f"Проверьте Steam AppID {APP}, BuildID {BUILD} и состояние игры: {manifest}")
    check((path / INFO).read_text().splitlines() == ["ThoriumGameLab", "Vietnam War"], "Исходный профиль изменён")
    return path


def isolated_gm(source):
    raw = (source / GM).read_bytes()
    for old, new in zip((b"ThoriumGameLab", b"Vietnam War"), PROFILE):
        check(raw.count(old) == 1 and len(old) == len(new), "Неизвестный формат globalgamemanagers")
        raw = raw.replace(old, new.encode("ascii"))
    return raw


def verify(source):
    local_dir(GAME)
    proof = load(QA / "lab.json")
    check(proof["build"] == BUILD and proof["profile"] == list(PROFILE), "Лаборатория другой сборки")
    for name in PROOF:
        check(sha(source / name) == proof["steam"][name], f"Изменён оригинал {name}")
        if name != GM:
            check(sha(GAME / name) == proof["steam"][name], f"Изменена копия {name}")
    check((GAME / GM).read_bytes() == isolated_gm(source), "Профиль globalgamemanagers не изолирован")
    check((GAME / INFO).read_text().splitlines() == list(PROFILE), "Профиль app.info не изолирован")
    check((GAME / "steam_appid.txt").read_text().strip() == APP, "Неверный steam_appid.txt")
    check(not (GAME / "steam_appid.txt").is_symlink(), "Ссылка вместо steam_appid.txt")
    check(not (GAME / "VietnamWar.Ru.install.json").exists(), "В лаборатории не должен работать установщик")
    check(not list((GAME / "BepInEx/patchers").rglob("*.dll")), "Обнаружен сторонний патчер")
    for folder in (GAME / "BepInEx", PLUGIN.parent, PLUGIN, PLUGIN / "ru", GAME / "BepInEx/config"):
        local_dir(folder)
    allowed = {PLUGIN / "VietnamWar.Ru.dll", PLUGIN.parent / "LocalizationQA.dll"}
    for dll in PLUGIN.parent.rglob("*.dll"):
        check(dll in allowed and dll.resolve() == dll, f"Посторонний модуль: {dll}")
    for name, digest in proof["runtime"].items():
        check(sha(GAME / name) == digest, f"Изменён загрузчик {name}")


def prepare(source, runtime):
    source = steam_game(source)
    local_dir(QA)
    QA.mkdir(parents=True, exist_ok=True)
    if not GAME.exists():
        check(not (QA / "lab.json").exists(), "Отсутствует игра в ранее созданной лаборатории")
        check((runtime / "BepInEx/interop/Assembly-CSharp.dll").is_file(), "Нужна рабочая копия BepInEx с interop")
        for name in PROOF:
            if name != GM:
                check(sha(runtime / name) == sha(source / name), f"Другая сборка у источника BepInEx: {name}")
        stage = QA / ("prepare-" + uuid.uuid4().hex)
        stage.mkdir()
        print(f"Однократная подготовка {stage}", flush=True)
        for folder in (DATA, "Vietnam War_BackUpThisFolder_ButDontShipItWithYourGame"):
            shutil.copytree(source / folder, stage / folder)
        for name in ("Vietnam War.exe", "UnityPlayer.dll", "baselib.dll", "GameAssembly.dll", "UnityCrashHandler64.exe"):
            shutil.copy2(source / name, stage / name)
        for folder in RUNTIME:
            shutil.copytree(runtime / folder, stage / folder)
        boot = ("winhttp.dll", "doorstop_config.ini", "BepInEx/config/BepInEx.cfg")
        for name in boot:
            (stage / name).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(runtime / name, stage / name)
        hashes = {n: sha(source / n) for n in PROOF}
        check(all(sha(stage / n) == h for n,h in hashes.items()), "Ошибка копирования игры")
        (stage / GM).write_bytes(isolated_gm(source))
        (stage / INFO).write_text("\n".join(PROFILE), encoding="ascii", newline="\n")
        (stage / "steam_appid.txt").write_text(APP, encoding="ascii")
        (stage / "BepInEx/plugins/VietnamWar.Ru/ru").mkdir(parents=True)
        (stage / "BepInEx/patchers").mkdir()
        runtime_proof = {n: sha(stage / n) for n in boot}
        for folder in ("core", "interop"):
            for file in (stage / "BepInEx" / folder).glob("*.dll"):
                runtime_proof[file.relative_to(stage).as_posix()] = sha(file)
        stage.rename(GAME)
        write_json(QA / "lab.json", {"profile":PROFILE, "build":BUILD, "steam":hashes, "runtime":runtime_proof})
    verify(source)


def ensure_idle():
    subprocess.run(["pwsh", "-NoProfile", "-Command",
                    "if(Get-Process 'Vietnam War' -ErrorAction SilentlyContinue){throw 'Закройте игру перед проверкой'}"],
                   check=True)


def sync_locale():
    dest = PLUGIN / "ru"
    files = {f.name: f for f in LOCALE.glob("*.tsv")}
    check("templates.tsv" in files and "text-menu.tsv" in files, "Неполная локаль")
    for f in dest.glob("*.tsv"):
        check(f.resolve() == f and f.stat().st_nlink == 1, f"Ссылка в лаборатории: {f}")
        if f.name not in files:
            f.unlink()
    for name, src in files.items():
        if not (dest/name).exists() or sha(dest/name) != sha(src):
            shutil.copy2(src, dest / name)
    cfg = GAME / "BepInEx/config/vietnamwar.ru.cfg"
    check(not cfg.is_symlink() and (not cfg.exists() or cfg.stat().st_nlink == 1), "Ссылка вместо конфигурации")
    cfg.write_text("[Language]\nRussian = true\n[Diagnostics]\nSurvey = false\n", encoding="utf-8")


def compile_modules(folder):
    """Reuse only assemblies built from identical code, references and compiler."""
    refs = GAME / "BepInEx"
    version = subprocess.check_output(["dotnet", "--version"], text=True).strip()
    inputs = [*sorted((ROOT / "src/VietnamWar.Ru").glob("*.cs*")),
              ROOT/"tools/Build-Plugin.ps1", ROOT/"tools/ReleaseVersion.ps1",
              HERE/"Build-Probe.ps1", *sorted(HERE.glob("*.cs")), QA/"lab.json"]
    key = hashlib.sha256((version + "".join(sha(f) for f in inputs)).encode()).hexdigest()
    marker = QA / "compiled.json"
    modules = [PLUGIN/"VietnamWar.Ru.dll", PLUGIN.parent/"LocalizationQA.dll"]
    check(all(not f.exists() or f.stat().st_nlink == 1 for f in modules), "Обнаружена жёсткая ссылка на модуль")
    if marker.is_file() and all(f.exists() for f in modules):
        if load(marker) == {"key":key, "outputs":[sha(f) for f in modules]}:
            return False
    for script, output in [(ROOT/"tools/Build-Plugin.ps1", folder/modules[0].name),
                           (HERE/"Build-Probe.ps1", folder)]:
        with (folder/"build.log").open("a", encoding="utf-8") as log:
            subprocess.run(["pwsh","-NoProfile","-File",script,"-BepInEx",refs,"-Output",output],
                           cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, check=True)
    for f in modules:
        shutil.copy2(folder/f.name, f)
    write_json(marker, {"key":key, "outputs":[sha(f) for f in modules]})
    return True


def launch(source, folder, tag, side, groups, timeout=360, *, wait_for_armourer=False, wait_for_delivery=False):
    import winreg
    from desktop import run_isolated
    ensure_idle()
    verify(steam_game(source))
    local_dir(folder)
    checkpoint = QA/f"{side}.json"
    expected = load(checkpoint) if checkpoint.is_file() else {}
    if expected:
        check(expected.get("province",0)>0 and expected.get("date"), "Повреждён паспорт сохранения")
    output = folder/f"{tag}.jsonl"
    log = folder/f"{tag}-unity.log"
    loader = GAME/"BepInEx/LogOutput.log"
    check(not output.exists() and not log.exists(), "Используйте новый каталог прогона")
    check("Russian = true" in (GAME/"BepInEx/config/vietnamwar.ru.cfg").read_text(), "Отключена локаль ru")
    env = dict(os.environ, RU_QA_BUILD=BUILD, RU_QA_OUT=str(output), RU_QA_GROUPS=",".join(groups),
               RU_QA_SIDE=side, RU_QA_PROVINCE=str(expected.get("province","")), RU_QA_DATE=expected.get("date",""))
    wait = wait_for_armourer and "equipment" in groups
    env["RU_QA_WAIT_ARMOURER"] = "1" if wait else "0"
    if wait:
        timeout += 480
    delivery = wait_for_delivery and "equipment" in groups
    env["RU_QA_WAIT_DELIVERY"] = "1" if delivery else "0"
    if delivery:
        # Return trips, several six-hour supply cycles in game time and two deliveries.
        timeout += 2400
    if "service" in groups:
        timeout += 480  # Up to three return trips with a 60 s base resupply timer.
    # Batch mode prevents cursor capture. Keep graphics enabled for UI measurements.
    # Unity can still activate a window on resize, so isolate it from the user's desktop.
    args = [GAME/"Vietnam War.exe", "-ru-qa", "-batchmode", "-screen-fullscreen","0","-screen-width","1920",
            "-screen-height","1080","-logFile",log]
    print(f"{tag}: {', '.join(groups)}", flush=True)
    previous_log = loader.stat().st_mtime_ns if loader.is_file() else None
    try:
        code = run_isolated(args, GAME, env, timeout)
    finally:
        if loader.is_file() and loader.stat().st_mtime_ns != previous_log:
            shutil.copy2(loader,folder/f"{tag}-plugin.log")
    check(log.is_file() and (GAME/DATA).as_posix().lower() in log.read_text(errors="replace").replace("\\","/").lower(),
          "Unity запущена вне лаборатории или не записала путь")
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, "\\".join(("Software", *PROFILE))):
        pass
    check(output.is_file(), "Нет журнала наблюдателя")
    seeded = False
    for line in output.read_text(encoding="utf-8-sig").splitlines():
        row = json.loads(line)
        if row.get("type") == "note" and row["message"].startswith("SEED "):
            _, province, date = row["message"].split(" ",2)
            check(not checkpoint.exists(), "Запрещена замена паспорта сохранения")
            write_json(checkpoint, {"province":int(province),"date":date})
            seeded = True
    check(code == 0, f"Игра завершилась с кодом {code}")
    return seeded
