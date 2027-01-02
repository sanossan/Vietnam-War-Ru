using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime;
using System.Text.Json;
using UnityEngine;
using UnityEngine.UI;

[BepInPlugin("vietnamwar.ru.qa", "Localization QA", "1.0.0")]
[BepInDependency("vietnamwar.ru")]
public sealed class QaPlugin : BasePlugin
{
    public override void Load()
    {
        if (!Environment.GetCommandLineArgs().Contains("-ru-qa")) return;
        QaStep.Log = Log;
        Application.runInBackground = true;
        AddComponent<QaDriver>();
    }
}

// Only expose Unity's Update to IL2CPP. The iterators remain managed.
public sealed class QaDriver : MonoBehaviour
{
    private readonly QaStep runner = new();
    public QaDriver(IntPtr native) : base(native) {}
    public void Update() => runner.Update();
}

public sealed partial class QaStep
{
    internal static ManualLogSource Log = null!;
    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private StreamWriter output = null!;
    private bool finished, Vc;
    private int resizeAttempts;
    private HashSet<string> requested = new();
    private IEnumerator<float>? steps;
    private float next;

    private static string Env(string key) => Environment.GetEnvironmentVariable("RU_QA_" + key)
        ?? throw new InvalidOperationException(key);
    private bool Want(string group) => requested.Contains(group);
    private void Emit(object entry) => output.WriteLine(JsonSerializer.Serialize(entry, Json));
    private void Note(string message)
    {
        Emit(new {type="note", message});
        Log.LogInfo(message);
    }
    private void Gap(string id, string reason) => Emit(new {type="gap", message=id+" — "+reason});
    private static void Require(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }

    private static void CheckProfile()
    {
        var info = File.ReadAllLines("Vietnam War_Data/app.info");
        Require(info.SequenceEqual(new[]{"VietnamRuAutoQ", "RuQ"+Env("BUILD")}), "Чужой профиль Unity");
        var data = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes("Vietnam War_Data/globalgamemanagers"));
        Require(info.All(data.Contains) && !data.Contains("ThoriumGameLab"), "Неверный globalgamemanagers");
    }

    public void Update()
    {
        if (finished || Time.realtimeSinceStartup < next) return;
        try
        {
            if (steps == null)
            {
                CheckProfile();
                output = new StreamWriter(new FileStream(Env("OUT"), FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                    { AutoFlush = true };
                requested = new HashSet<string>(Env("GROUPS").Split(','));
                Vc = Env("SIDE") == "vc";
                steps = Run().GetEnumerator();
            }
            if (Screen.width != 1920 || Screen.height != 1080)
            {
                // StartMenu can reset the window after scene initialization.
                Require(++resizeAttempts <= 12, $"Разрешение {Screen.width}×{Screen.height}");
                Note($"Ожидание Full HD, сейчас {Screen.width}×{Screen.height}");
                Screen.SetResolution(1920,1080,FullScreenMode.Windowed);
                next = Time.realtimeSinceStartup + .5f;
                return;
            }
            if (steps.MoveNext())
            {
                next = Time.realtimeSinceStartup + steps.Current;
                return;
            }
            Emit(new {type="done"});
        }
        catch (Exception ex)
        {
            Log.LogError(ex);
            if (output != null) Emit(new {type="error", message=ex.ToString()});
        }
        finished = true;
        output?.Dispose();
        Application.Quit();
    }

    private bool Press(string path)
    {
        var button = GameObject.Find(path)?.GetComponent<Button>();
        if (!button || !button!.isActiveAndEnabled || !button.interactable) return false;
        Note("Нажата кнопка " + path);
        button.onClick.Invoke();
        return true;
    }

    private void ClickRequired(string path) => Require(Press(path), "Недоступна кнопка " + path);

    private IEnumerable<float> SelectSide()
    {
        var stop = Time.realtimeSinceStartup + 40;
        while (!StartMenuControl.Instance || !GameObject.Find("Canvas/MainMenuOn/PlayContinueButton") ||
               !GameObject.Find("Canvas/Languages/Russian"))
        {
            Require(Time.realtimeSinceStartup < stop, "Главное меню с русификатором не загрузилось");
            yield return .2f;
        }
        yield return .4f;
        if (GameManager.Instance.Faction != (Vc ? 2 : 1))
        {
            ClickRequired("ChangeMenuFactionButton");
            yield return .35f;
        }
        Require(GameManager.Instance.Faction == (Vc ? 2 : 1), "Не выбрана нужная сторона");
        Require(GameObject.Find("Canvas/MainMenuOn/PlayContinueButton/Text").GetComponent<Text>().text == "Загрузить игру",
            "Нет русской подписи загрузки");
    }

    private IEnumerable<float> Run()
    {
        Require(Application.isBatchMode, "Проверка остановлена до загрузки карты. Для запуска нужен -batchmode.");
        Note("Unity работает в пакетном режиме без пользовательского ввода.");
        Note($"PROFILE {Env("BUILD")} {Env("SIDE")} {Screen.width}x{Screen.height}");
        foreach (var t in SelectSide()) yield return t;
        Inspect("start.main");
        if (Want("gunshop"))
        {
            foreach (float t in CheckGunshop()) yield return t;
            yield break;
        }
        if (Want("guide"))
        {
            foreach (var t in Guide()) yield return t;
            foreach (var t in SelectSide()) yield return t;
        }
        if (Want("menu") || Want("career") || Want("slots"))
        {
            foreach (var t in Menu()) yield return t;
            foreach (var t in SelectSide()) yield return t;
        }
        bool transport = Want("river") || Want("air") || Want("service");
        if (!transport && !requested.Overlaps(new[]{"save","combat","equipment","player","world","missions","hud"})) yield break;

        string key = Vc ? "GameSavedUSA" : "GameSavedCSA";
        string date = Vc ? "USaveTime" : "CSAveTime";
        bool seed = PlayerPrefs.GetInt(key) == 0;
        var expected = Env("PROVINCE");
        Require((expected == "") == seed, "Ячейка не соответствует паспорту тестового сохранения");
        if (!seed) Require(PlayerPrefs.GetString(date) == Env("DATE"), "Изменилась дата сохранения");
        // Early fixtures were saved before the game had spawned the squad. Do not overwrite them.
        if (transport) Require(!Vc && !seed, "Для отдельной карьеры нужна готовая ячейка США.");
        bool fresh = transport || (!seed && Want("equipment") && Env("WAIT_DELIVERY") == "1") ||
            (!seed && (Want("combat") || Want("equipment")) &&
            PlayerPrefs.GetInt(Vc ? "USoldiersInPlayerSquad" : "CSoldiersInPlayerSquad") == 0);
        if (seed || fresh)
        {
            if (fresh) Note("Начинаем временную кампанию без записи в ячейку.");
            var branch = Vc ? "VietcongButton" : Want("river") ? "MRFButton" : Want("air") ? "ArmyAviatorButton" : "ArmyButton";
            foreach (var name in new[]{"BattleRetireButton","YesButton", "Canvas/LoyaltySelectMenu/"+(Vc?"NVAButton":"USAButton"),
                branch, "ConfirmButton","PlayJoinArmyButton"})
            {
                ClickRequired(name);
                yield return .35f;
            }
        }
        else
        {
            ClickRequired("PlayContinueButton");
        }
        float until = Time.realtimeSinceStartup + 180;
        while (!QuickTextUI.Instance || !ProvinceManager.Instance || ProvinceManager.Instance.ActiveProvince == 0 ||
               LoadingTextMainScene.Instance?.LoadingText?.isActiveAndEnabled == true)
        {
            Require(Time.realtimeSinceStartup < until, "Не загрузилась провинция");
            yield return .3f;
        }
        yield return .4f;
        var province = ProvinceManager.Instance.ActiveProvince;
        Require(GameManager.Instance.Faction == (Vc?2:1), "Сторона на карте не совпала");
        Require(!GameObject.Find("Canvas/Languages") && !GameObject.Find("Canvas/RuUpdate"), "Панели меню остались на карте");
        if (seed || fresh)
        {
            float deadline = Time.realtimeSinceStartup + 24;
            while (Time.realtimeSinceStartup < deadline)
            {
                var team = SquadManager.Instance;
                if (team && team.PlayerSquad && team.SoldiersInPlayerSquad.Count >= 9 &&
                    (Vc || team.PlayerSquad.SquadRadio)) break;
                yield return .25f;
            }
            int count = SquadManager.Instance?.SoldiersInPlayerSquad.Count ?? 0;
            Note($"Бойцов после развёртывания: {count}.");
            if (seed) Require(count >= 9, "Первое сохранение отменено, отделение не сформировано.");
            yield return .25f;
        }
        if (seed)
        {
            CheckProfile();
            Require(PlayerPrefs.GetInt(key) == 0, "Ячейка занята, перезапись запрещена");
            GameMainUI.Instance.SaveNoExitVietnamGame();
            PlayerPrefs.Save();
            yield return .25f;
            var text = QuickTextUI.Instance.QuickTextDisplay;
            Require(PlayerPrefs.GetInt(key) == 1 && !string.IsNullOrEmpty(PlayerPrefs.GetString(date)), "Нет сохранения");
            Note("SEED " + province + " " + PlayerPrefs.GetString(date));
            Inspect("save.created");
            Require(text.isActiveAndEnabled && text.text == "Сохранение…", "Нет сообщения о сохранении");
            yield return 2f;
        }
        else if (fresh)
        {
            if (transport)
            {
                Require(GameManager.Instance.ArmyBranchUS == (Want("river") ? 3 : Want("air") ? 4 : 1), "Не совпал род войск США.");
                if (Want("air")) Require(GameManager.Instance.ArmySubPilotBranchUS == 1, "Не выбрана армейская авиация.");
            }
            Inspect(transport ? requested.Single() + ".deployment" : "field.deployment");
        }
        else
        {
            Require(province.ToString() == expected, $"Ожидалась провинция {expected}, загружена {province}");
            Require(PlayerPrefs.GetString(date) == Env("DATE"), "Изменилась дата сохранения");
            Note("LOAD " + province + " " + PlayerPrefs.GetString(date));
            Inspect("save.loaded");
        }
        foreach (var t in World()) yield return t;
        if (fresh || (Want("world") && !seed))
            Require(PlayerPrefs.GetInt(key) == 1 && PlayerPrefs.GetString(date) == Env("DATE"),
                "Проверка кампании изменила сохранение.");
    }

    private static float[]? Box(Text label)
    {
        var vertices = new Il2CppSystem.Collections.Generic.List<UIVertex>();
        label.cachedTextGenerator.GetVertices(vertices);
        var rect = label.rectTransform;
        float unit = label.pixelsPerUnit;
        float x0 = float.PositiveInfinity, y0 = x0, x1 = -x0, y1 = -x0;
        for (int i=0; i+3<vertices.Count; i+=4)
        {
            if (vertices[i].position == vertices[i+2].position) continue;
            for (int j=i; j<i+4; j++)
            {
                var p = rect.TransformPoint(vertices[j].position/unit);
                x0 = Math.Min(x0,p.x); x1 = Math.Max(x1,p.x);
                y0 = Math.Min(y0,p.y); y1 = Math.Max(y1,p.y);
            }
        }
        if (x1 <= x0 || y1 <= y0) return null;
        var shadow = label.GetComponent<Shadow>()?.effectDistance ?? Vector2.zero;
        float px = Math.Abs(rect.TransformPoint(new Vector3(shadow.x,0,0)).x - rect.TransformPoint(Vector3.zero).x);
        return new[]{x0-px,y0,x1+px,y1};
    }

    private void Inspect(string id, bool diagnostic = false, Transform? root = null)
    {
        Require(Screen.width == 1920 && Screen.height == 1080, "Изменилось разрешение");
        Canvas.ForceUpdateCanvases();
        Emit(new {type="screen", id, diagnostic, width=Screen.width, height=Screen.height});
        foreach (var obj in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Text>(),false))
        {
            var label = obj.TryCast<Text>();
            if (!label || !label!.isActiveAndEnabled || string.IsNullOrWhiteSpace(label.text) || label.color.a <= 0) continue;
            if (root && !label.transform.IsChildOf(root)) continue;
            var canvas = label.GetComponentInParent<Canvas>();
            if (!canvas || !canvas!.isActiveAndEnabled || canvas.rootCanvas.renderMode == RenderMode.WorldSpace) continue;
            var value = label.text;
            var gen = label.cachedTextGenerator;
            var settings = label.GetGenerationSettings(label.rectTransform.rect.size);
            var unbounded = new TextGenerator();
            settings.verticalOverflow = VerticalWrapMode.Overflow;
            unbounded.Populate(value, settings);
            string path = label.name;
            for (var p=label.transform.parent; p; p=p.parent) path=p.name+"/"+path;
            bool cyrillic = value.Where(c=>c>=0x0400 && c<=0x04ff).All(c=>label.font && label.font.HasCharacter(c));
            Emit(new {type="label", path, value, shown=gen.characterCountVisible, full=unbounded.characterCountVisible,
                cyrillic, lines=gen.lineCount, box=Box(label)});
        }
    }
}
