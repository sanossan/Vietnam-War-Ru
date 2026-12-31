using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UI;

namespace VietnamWar.Ru;

[BepInPlugin("vietnamwar.ru", "Vietnam War — русский язык", ReleaseVersion.Current)]
public sealed class Plugin : BasePlugin
{
    private const string ChargeButton = "SoldiersChargeForwardButtonF4";
    private const string ChargeCaption = ChargeButton + "/NameText";
    private const string WaypointCaption = ChargeButton + "/WaypointText";
    private const string RationsMenu = "RationsSubMenuMainUI";
    private const string RationsMeatCaption = RationsMenu + "/MeatNameText";

    internal static Catalog Locale = null!;
    internal static ManualLogSource Logger = null!;
    internal static ConfigEntry<bool> Survey = null!;
    internal static Font? Cyrillic;
    private static readonly Dictionary<int, byte[]> FontGlyphs = new();

    private static ConfigEntry<bool> russian = null!;
    internal static bool Russian => russian.Value;

    internal static void SelectLanguage(bool useRussian)
    {
        if (Russian == useRussian || SceneName != "StartMenu") return;
        russian.Value = useRussian;
        // Recreate serialized labels, fonts and layout from the original scene.
        UnityEngine.SceneManagement.SceneManager.LoadScene("StartMenu");
    }

    public override void Load()
    {
        string directory = Path.Combine(Paths.PluginPath, "VietnamWar.Ru", "ru");
        Locale = new Catalog(directory);
        Logger = Log;
        russian = Config.Bind("Language", "Russian", true, "Русский язык. Отключите для английского.");
        Survey = Config.Bind("Diagnostics", "Survey", false, "Записывать неизвестные экранные строки.");
        Cyrillic = Resources.GetBuiltinResource<Font>("Arial.ttf");
        var harmony = new Harmony("vietnamwar.ru");
        if (Directory.Exists(Path.Combine(directory, "newspapers")))
            Newspapers.Install(harmony, directory);
        Patch(harmony, AccessTools.PropertySetter(typeof(Text), nameof(Text.text)), nameof(TranslateText));
        Patch(harmony, AccessTools.PropertySetter(typeof(TextMesh), nameof(TextMesh.text)), nameof(TranslateMesh));
        Patch(harmony, AccessTools.DeclaredMethod(typeof(GameMainUI), nameof(GameMainUI.MapButtonClick)),
            nameof(TranslateMap), postfix: true);
        LocalizationBehaviour.ScanUiPeriodically = !Patch(harmony,
            AccessTools.DeclaredMethod(typeof(Text), "OnEnable"), nameof(TranslateEnabledText), postfix: true);
        AddComponent<LocalizationBehaviour>();
        Log.LogInfo($"ru: {Locale.TextCount} строк.");
    }

    private bool Patch(Harmony harmony, MethodInfo? method, string handler, bool postfix = false)
    {
        if (method is null)
        {
            Log.LogWarning($"Не найден метод Unity для {handler}.");
            return false;
        }

        try
        {
            var patch = new HarmonyMethod(typeof(Plugin), handler);
            if (postfix)
                harmony.Patch(method, postfix: patch);
            else
                harmony.Patch(method, prefix: patch);
            return true;
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Не удалось подключиться к {method}: {ex.Message}");
            return false;
        }
    }

    private static void TranslateEnabledText(Text __instance) => CheckText(__instance, SceneName);

    private static void TranslateMap(GameMainUI __instance)
    {
        if (!Russian || !__instance)
            return;
        try
        {
            // Serialized map labels become visible together, without calling the text setter.
            // Finish before the camera renders, independently of the world scan's cursor.
            var map = __instance.Map;
            if (!map || !map.activeInHierarchy)
                return;
            var labels = new Il2CppSystem.Collections.Generic.List<TextMesh>();
            map.GetComponentsInChildren<TextMesh>(false, labels);
            string scene = SceneName;
            int count = labels.Count;
            for (int i = 0; i < count; i++)
                CheckMesh(labels[i], scene);
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Карта будет переведена при общем обходе сцены: {ex.Message}");
        }
    }

    internal static void CheckText(Text? label, string scene)
    {
        if (!Russian || !label || !label!.isActiveAndEnabled)
            return;
        var source = label.text;
        if (string.IsNullOrWhiteSpace(source))
            return;
        var name = label.name;
        var context = TextContext(label, name, source);
        var replacement = TranslateLabel(scene, context, source);
        if (replacement is not null)
        {
            ApplyFont(label, context, source, replacement);
            if (replacement != source)
            {
                ObserveTranslation(scene, name, source, replacement);
                label.text = replacement;
            }
        }
        else if (Survey.Value && !source.Any(character => character is >= '\u0400' and <= '\u04ff'))
            ObserveText(scene, name, source);
    }

    private static void TranslateText(Text __instance, ref string __0)
    {
        if (!Russian || !__instance || string.IsNullOrEmpty(__0))
            return;
        var scene = SceneName;
        var name = __instance.name;
        var context = TextContext(__instance, name, __0);
        var translation = TranslateLabel(scene, context, __0);
        if (translation is not null)
        {
            ApplyFont(__instance, context, __0, translation);
            ObserveTranslation(scene, name, __0, translation);
            __0 = translation;
        }
        else
            ObserveText(scene, name, __0);
    }

    private static string? TranslateLabel(string scene, string context, string source)
    {
        // Some food stalls omit the product name. Resolve it before the
        // catalogue caches identical prices for different foods.
        if (context == "ShopkeeperText" && source.StartsWith("Buy  ", StringComparison.Ordinal))
        {
            var shop = ShopkeeperUI.Instance?.activeShopVietnam;
            if (shop && string.IsNullOrWhiteSpace(shop!.ProductOrServiceName) && source == $"Buy  {shop.Price}$")
            {
                var product = shop.ShopType switch
                {
                    18 => "Chicken",
                    19 => "Pizza slice",
                    20 => "Taco",
                    21 => "Donuts",
                    _ => null
                };
                if (product is not null)
                    source = $"Buy {product} {shop.Price}$";
            }
        }
        // RetakeFallenBaseMission appends the TextMesh object instead of its
        // text. Resolve the real base before caching two otherwise equal orders.
        const string mesh = "BaseName (UnityEngine.TextMesh)";
        if (context == "MissionText" && source.Contains(mesh, StringComparison.Ordinal))
        {
            var name = MissionSetupManager.Instance?.baseToRetake?.RefStrongholdControl?.StrongholdName;
            if (!string.IsNullOrWhiteSpace(name))
                source = source.Replace(mesh, name);
        }
        return Locale.Translate(scene, context, source);
    }

    private static string TextContext(Text label, string name, string source)
    {
        if (name == "NameText" && source.Trim() == "Charge" && label.transform.parent?.name == ChargeButton)
            return ChargeCaption;
        if (name == "WaypointText" && source.Trim() == "Waypoint" && label.transform.parent?.name == ChargeButton)
            return WaypointCaption;
        if (name == "NameText" && source.Trim() == "Radio" && label.transform.parent?.name == "Button2" &&
            label.transform.parent.parent?.name == "SubmenuF2")
            return "SubmenuF2/Button2/NameText";
        if (name == "DifficultyDisplayText" && label.transform.parent?.name == "QualityLevel")
            return "QualityLevel/DifficultyDisplayText";
        if (name == "Text" && source.Trim() == "Confirm" && label.transform.parent?.name == "ConfirmButton" &&
            label.transform.parent.parent?.name is "CorpTextButtons" or "CorpsSelectMenuVC")
            return "CorpsSelect/ConfirmButton/Text";
        if (name == "Text" && source.Trim() == "< Back" &&
            label.transform.parent?.name == "BackButton" &&
            label.transform.parent.parent?.name == "SettingsGeneralSettings" &&
            label.transform.parent.parent.parent?.name is "SettingsMenuUI_Off" or "SettingsMenu")
            return "SettingsGeneralSettings/BackButton/Text";
        if (name == "NameText" && label.transform.parent?.name is "RationSub3" or "RationSub4" &&
            label.transform.parent?.parent?.name == RationsMenu)
            return RationsMeatCaption;
        if (name == "MainText" && label.transform.parent?.name == "GeneralInfo")
            return Catalog.CharacterSummary;
        if (name is "Equipment1" or "Equipment2" or "Equipment3")
            return Catalog.CharacterEquipment;
        if (name is "SpecialItem1" or "SpecialItem2" or "SpecialItem3")
            return Catalog.CharacterSpecialItem;
        if (name is "SkillsMainText" or "SkillsMainText2" &&
            label.transform.parent?.name is "SkillsUI" or "SkillsUIpage2" or "SkillsUIpage3")
            return Catalog.CharacterSkills;
        return name;
    }

    internal static void CheckMesh(TextMesh? label, string scene)
    {
        if (!label || !label!.gameObject.activeInHierarchy)
            return;
        var source = NativeUnity.MeshText(label);
        if (string.IsNullOrWhiteSpace(source))
            return;
        var replacement = Locale.Translate(scene, label.name, source);
        if (replacement is not null && replacement != source)
        {
            NativeUnity.EnsureMeshFont(label, replacement);
            label.text = replacement;
        }
    }

    private static void TranslateMesh(TextMesh __instance, ref string __0)
    {
        if (!Russian || !__instance || string.IsNullOrEmpty(__0))
            return;
        var translation = Locale.Translate(SceneName, __instance.name, __0);
        if (translation is not null)
        {
            NativeUnity.EnsureMeshFont(__instance, translation);
            __0 = translation;
        }
    }

    internal static void ApplyFont(Text label, string name, string source, string translated)
    {
        if (Cyrillic && !HasCyrillic(label.font, translated))
            label.font = Cyrillic;
        if (name == "LoadoutNameText" && label.transform.parent is { } loadoutRow &&
            loadoutRow.parent?.name == "HeliLoadoutMenu")
        {
            for (int i = 0; i < loadoutRow.childCount; i++)
            {
                var sibling = loadoutRow.GetChild(i);
                if (sibling.name != "LoadoutInfoText")
                    continue;

                // The two labels share a line and their text rectangles can overlap.
                var info = sibling.GetComponent<Text>();
                if (!info)
                    break;
                var infoRect = info.rectTransform;
                var title = label.rectTransform;
                var infoLeftEdge = infoRect.TransformPoint(new Vector3(infoRect.rect.xMin, 0, 0));
                float width = title.InverseTransformPoint(infoLeftEdge).x - title.rect.xMin - 8;
                if (width > 0)
                {
                    FitTextWidth(label, translated, Math.Min(title.rect.width, width), info.fontSize);
                    return;
                }
                break;
            }
        }
        if (name == "Text" && label.transform.parent is { } buildButton &&
            buildButton.name.StartsWith("BuildButton", StringComparison.Ordinal) &&
            buildButton.parent?.parent?.name is "BuildUI_USA" or "BuildUI_VC")
        {
            FitTextWidth(label, translated, label.rectTransform.rect.width - 2, label.fontSize);
            return;
        }
        if (name == "NameText" && label.transform.parent?.name == "SoldiersNearFollowButtonF5")
        {
            FitTextWidth(label, translated, label.rectTransform.rect.width - 4, label.fontSize);
            return;
        }
        if (name is "NameText" or RationsMeatCaption && label.transform.parent?.parent?.name == RationsMenu)
        {
            // Reserve room on both sides for the outlined caption.
            FitTextWidth(label, translated, label.rectTransform.rect.width - 8, 20);
            return;
        }
        if (name is Catalog.CharacterEquipment or Catalog.CharacterSpecialItem)
        {
            FitTextWidth(label, translated, label.rectTransform.rect.width - 8, 32);
            return;
        }
        if (name is "WeaponToPickupText" or "WeaponToDropText" or "RequiredRankText" &&
            label.transform.parent?.name == "WeaponSupplyDisplyUI")
        {
            FitTextWidth(label, translated, label.rectTransform.rect.width - 8, 40);
            return;
        }
        if (name is "SubTextUS" or "SubTextVCNVA" && label.transform.parent?.name == "PlayContinueButton")
        {
            FitContinueSummary(label, translated);
            return;
        }
        if (name is "SavedGameInfoCSAText" or "SavedGameInfoVCText" &&
            label.GetComponentInParent<Canvas>()?.rootCanvas.transform.TryCast<RectTransform>() is { } canvas)
        {
            // The save detail rectangles extend beyond the right edge of the menu.
            var rect = label.rectTransform;
            var rightEdge = canvas.TransformPoint(new Vector3(canvas.rect.xMax, 0, 0));
            float visibleWidth = rect.InverseTransformPoint(rightEdge).x - rect.rect.xMin;
            FitTextWidth(label, translated, Math.Min(rect.rect.width, visibleWidth) - 24, 60);
            return;
        }
        if (name is "TerrainCratersText" or "TreeDestructionText" or "DayNightText" or "PreLoadRegions"
            or "FullScreenSettingText" or "ViewDistModifier" or "NonStopMusicText" or "LessArtilleryText"
            or "InvertedFlightControlsText" or "InvertedInfantryControlsText" or "YawRollFlightControlsText" &&
            label.transform.parent?.parent?.name is "SettingsGeneralSettings" or "SettingsGeneralPage2"
                or "SettingsGraphics" or "SettingsAudio" or "SettingsControlsMenu")
        {
            // These rows share a 425-unit caption column before the left arrow button.
            FitTextWidth(label, translated, 420, 40);
            return;
        }
        if (name == "Text" && source == "Apply" && label.transform.parent?.name == "ApplySettings" &&
            label.transform.parent.parent?.parent?.name == "SettingsGraphics")
        {
            const int buttonWidth = 210;
            var button = label.transform.parent.Cast<RectTransform>();
            button.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, buttonWidth);
            label.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, buttonWidth);
            FitTextWidth(label, translated, buttonWidth - 10, 40);
            return;
        }
        if (!label.resizeTextForBestFit && label.fontSize >= 12 && label.verticalOverflow == VerticalWrapMode.Truncate)
        {
            label.resizeTextMaxSize = label.fontSize;
            label.resizeTextMinSize = Math.Max(10, label.fontSize * 3 / 4);
            label.resizeTextForBestFit = true;
        }
        if (name is "SkillGainLine1" or "SkillGainLine2" or "SkillGainLine3" or "SkillGainLine4" && label.resizeTextForBestFit)
        {
            int minimum = Math.Max(10, label.resizeTextMaxSize / 2);
            if (label.resizeTextMinSize > minimum)
                label.resizeTextMinSize = minimum;
        }
        if (name == ChargeCaption)
        {
            // Leave room for both outlines at the bottom of the F4 button.
            var rect = label.rectTransform;
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, -7);
        }
        if (name is "BetaText" or "BetaText (1)" && label.transform.parent?.name == "CorpContinueButton")
        {
            // Leave room for «Род войск» between the badges.
            const float badgeOffset = 250;
            var rect = label.rectTransform;
            rect.anchoredPosition = new Vector2(Mathf.Sign(rect.anchoredPosition.x) * badgeOffset, rect.anchoredPosition.y);
        }
        if (name == "TextShadow" && label.resizeTextForBestFit)
            MatchButtonShadow(label, source, translated);
    }

    private static void FitContinueSummary(Text label, string text)
    {
        // The flag edges are at x = ±270 in both versions of the button.
        // Leave 10 canvas units on each side and fit the whole summary on one line.
        const int width = 520;
        label.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
        FitTextWidth(label, text, width, 32);
    }

    private static void FitTextWidth(Text label, string text, float width, int maxFontSize)
    {
        label.resizeTextForBestFit = false;

        var settings = label.GetGenerationSettings(label.rectTransform.rect.size);
        settings.horizontalOverflow = HorizontalWrapMode.Overflow;
        var generator = new TextGenerator();
        float availableWidth = width * label.pixelsPerUnit;
        settings.fontSize = maxFontSize;
        while (settings.fontSize > 1 && generator.GetPreferredWidth(text, settings) > availableWidth)
            settings.fontSize--;
        label.fontSize = settings.fontSize;
    }

    private static void MatchButtonShadow(Text foreground, string source, string translated)
    {
        // The career buttons call the white foreground TextShadow and the black offset copy Text.
        var foregroundRect = foreground.rectTransform;
        var parent = foregroundRect.parent;
        if (!parent || !parent.GetComponent<Button>())
            return;

        for (int i = 0; i < parent.childCount; i++)
        {
            var child = parent.GetChild(i);
            if (child.name != "Text")
                continue;
            var shadow = child.GetComponent<Text>();
            if (!shadow || (shadow.text != source && shadow.text != translated))
                continue;

            var shadowRect = shadow.rectTransform;
            if (shadowRect.anchorMin != foregroundRect.anchorMin ||
                shadowRect.anchorMax != foregroundRect.anchorMax || shadowRect.pivot != foregroundRect.pivot)
                continue;

            // Both layers must wrap within the same bounds, while retaining the authored offset.
            int minimum = Math.Max(10, foreground.resizeTextMaxSize / 2);
            foreground.resizeTextMinSize = Math.Min(foreground.resizeTextMinSize, minimum);
            shadow.resizeTextMinSize = foreground.resizeTextMinSize;
            shadow.resizeTextMaxSize = foreground.resizeTextMaxSize;
            shadow.resizeTextForBestFit = true;
            shadowRect.sizeDelta = foregroundRect.sizeDelta;
            return;
        }
    }

    internal static bool HasCyrillic(Font? font, string text)
    {
        byte[]? glyphs = null;
        foreach (var character in text)
        {
            if (character is < '\u0400' or > '\u04ff')
                continue;
            if (glyphs is null)
            {
                if (!font)
                    return false;
                int id = font!.GetInstanceID();
                if (!FontGlyphs.TryGetValue(id, out glyphs))
                {
                    if (FontGlyphs.Count >= 32)
                        FontGlyphs.Clear();
                    FontGlyphs[id] = glyphs = new byte[256];
                }
            }
            int index = character - '\u0400';
            if (glyphs[index] == 0)
                glyphs[index] = font!.HasCharacter(character) ? (byte)1 : (byte)2;
            if (glyphs[index] == 2)
                return false;
        }
        return true;
    }

    private static readonly HashSet<(string Scene, string Name, string Value)> SeenText = new();
    private static readonly HashSet<(string Scene, string Name, string Value)> SeenTranslations = new();
    internal static string SceneName => NativeUnity.ActiveScene();

    internal static void ObserveText(string scene, string name, string value)
    {
        if (!Survey.Value || !value.Any(character => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z'))
            return;
        if (SeenText.Add((scene, name, value)))
            Logger.LogInfo("TEXT " + JsonSerializer.Serialize(new { scene, name, value }));
    }

    internal static void ObserveTranslation(string scene, string name, string source, string translation)
    {
        if (!Survey.Value)
            return;
        if (SeenTranslations.Add((scene, name, source)))
            Logger.LogInfo("RU " + JsonSerializer.Serialize(new { scene, name, source, translation }));
    }
}

public sealed class LocalizationBehaviour : MonoBehaviour
{
    internal static bool ScanUiPeriodically;
    private static readonly long ScanBudget = Stopwatch.Frequency / 2000;
    private Il2CppReferenceArray<UnityEngine.Object>? pending;
    private int nextLabel;
    private bool scanUi = true;
    private float nextScan;
    private string scanScene = "";

    public LocalizationBehaviour(IntPtr native) : base(native) { }

    public void Update()
    {
        UpdateClient.Tick();
        if (!Plugin.Russian)
        {
            pending = null;
            scanUi = true;
            return;
        }
        if (pending is null)
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextScan)
                return;

            nextScan = now + (ScanUiPeriodically ? 0.4f : 0.8f);
            scanScene = Plugin.SceneName;
            // Catch labels enabled before the hook was installed. TextMesh has no
            // OnEnable callback and still needs discovery for serialized world text.
            var type = scanUi ? Il2CppType.Of<Text>() : Il2CppType.Of<TextMesh>();
            pending = UnityEngine.Object.FindObjectsOfType(type, false);
            nextLabel = 0;
            return;
        }

        if (Plugin.SceneName != scanScene)
        {
            pending = null;
            scanUi = ScanUiPeriodically;
            nextScan = 0;
            return;
        }

        long deadline = Stopwatch.GetTimestamp() + ScanBudget;
        int count = pending.Length;
        while (nextLabel < count)
        {
            var item = pending[nextLabel++];
            if (scanUi)
                Plugin.CheckText(item?.TryCast<Text>(), scanScene);
            else
                Plugin.CheckMesh(item?.TryCast<TextMesh>(), scanScene);
            if (Stopwatch.GetTimestamp() >= deadline)
                break;
        }

        if (nextLabel == count)
        {
            pending = null;
            scanUi = ScanUiPeriodically && !scanUi;
        }
    }

}
