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
    private const string WeaponSlot = Catalog.WeaponSlot;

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
        Patch(harmony, AccessTools.DeclaredMethod(typeof(BaseCommandPanel), "Start"),
            nameof(LayoutCommandBoard), postfix: true);
        Patch(harmony, AccessTools.DeclaredMethod(typeof(GameMainUI), nameof(GameMainUI.MapButtonClick)),
            nameof(TranslateMap), postfix: true);
        Patch(harmony, AccessTools.DeclaredMethod(typeof(DetectionProbe), "OnEnable"),
            nameof(TranslateSensor), postfix: true);
        Patch(harmony, AccessTools.DeclaredMethod(typeof(StrongholdControl), "OnEnable"),
            nameof(TranslateLandingZone), postfix: true);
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
        if (HandleChatInput(label, name, source))
            return;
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
        var name = __instance.name;
        if (HandleChatInput(__instance, name, __0))
            return;
        var scene = SceneName;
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

    private static bool HandleChatInput(Text label, string name, string source)
    {
        // The game reads the original prompt. Keep player input out of the
        // translation cache and survey log, including when the UI is reopened.
        if (name != "ChatInputField")
            return false;
        EnsureCyrillic(label, source);
        return true;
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
        // Model codes must fit reused slots. BuildInfo also copies a translated
        // US description straight into the VC field before enabling it.
        return Locale.Translate(scene, context, source) ??
            (context == WeaponSlot || (context == Catalog.BuildInfo && source.Any(c => c is >= '\u0400' and <= '\u04ff'))
                ? source : null);
    }

    private static string TextContext(Text label, string name, string source)
    {
        if (name == "NameHeader" && label.isActiveAndEnabled && passportHeadline is null &&
            label.transform.parent?.parent is { } document && document.name == "PassportOpenUI")
            MoveHeadlineAbovePassport(label, document.gameObject);
        if (name == "SuppliesText" && label.isActiveAndEnabled && label.transform.parent is { } menu &&
            menu.name is "BuildUI_USA" or "BuildUI_VC" && buildPanel != menu.gameObject)
        {
            buildPanel = menu.gameObject;
            RefreshGains();
        }
        // A FAC report opens while the receiver still lists commands on the right.
        // Keep the entire message, including both reply keys, together on the left.
        if (name == "IncomingMessageText" && label.transform.parent is { } incoming &&
            incoming.name == "OperateAircraftIncomingMsgUI")
            PlaceHud(label, incoming.Cast<RectTransform>(), x: 550, y: 680, reference: label.rectTransform);
        // Aircraft designations can be unchanged by translation. The queue of radio
        // replies occupies the band above the aircraft title.
        if (name == "AircraftNameText" && label.transform.parent?.name == "NearAircraftUI_Off")
        {
            label.alignment = TextAnchor.MiddleCenter;
            PlaceHud(label, label.rectTransform, y: 765);
            FitTextWidth(label, source, Math.Min(label.rectTransform.rect.width - 6, 660), 42);
        }
        if (name == "RiceText" && label.transform.parent is { } rice && rice.name == "Rice" &&
            rice.parent is { } garrison && garrison.name == "VietcongUI" && garrison.parent?.name == "BaseManageUI")
        {
            // After the first command post the building instructions disappear.
            // Keep the stock, its icon and F7 together under the base name, out
            // of the four simultaneous messages that a delivery can trigger.
            var command = BaseCommandManager.Instance;
            bool established = command && command.Bases.Count > 0 && command.NearestBase < command.Bases.Count;
            var group = garrison.Cast<RectTransform>();
            group.anchoredPosition = new Vector2(established ? -684 : 0, group.anchoredPosition.y);
        }
        if (name == "ProvinceText" && label.transform.parent?.name == "BaseManageUI")
            return "ProvinceNameHeaderText";
        if (name == "ProvinceNameText" && label.transform.parent?.name == "VillageMainUI")
        {
            PlaceHud(label, label.transform.parent.Cast<RectTransform>(), x: 376, reference: label.rectTransform);
            return "ProvinceNameHeaderText";
        }
        if (name == "BaseNameText" && label.transform.parent?.name == "BaseManageUI")
            return "BaseName";
        // Durability is numeric even in Russian. It shares the row with the magazine counter.
        if (name == "DurabilityText" && label.transform.parent?.name is "MGTextUI" or "Texts" &&
            (HudChild(label.transform.parent, "MagsLeftText") ?? HudChild(label.transform.parent, "MagazinesLeftText")) is { } mags &&
            mags.gameObject.activeSelf)
            PlaceHud(label, label.rectTransform, y: 18);
        if (name == "SoldierName1" && label.transform.parent?.parent is { } roster && roster.name == "SquadMembers")
            PlaceHud(label, roster.Cast<RectTransform>(), y: 775, reference: label.rectTransform);
        if (name == "NameText" && source.Trim() == "Charge" && label.transform.parent?.name == ChargeButton)
            return ChargeCaption;
        if (name == "NameText" && label.transform.parent?.parent?.name is "WeaponButtons1to4" or "WeaponButtons5to10")
            return WeaponSlot;
        if (name == "WaypointText" && source.Trim() == "Waypoint" && label.transform.parent?.name == ChargeButton)
            return WaypointCaption;
        if (name == "NameText" && source.Trim() == "Radio" && label.transform.parent?.name == "Button2" &&
            label.transform.parent.parent?.name == "SubmenuF2")
            return "SubmenuF2/Button2/NameText";
        if (name == "DifficultyDisplayText" && label.transform.parent?.name == "QualityLevel")
            return "QualityLevel/DifficultyDisplayText";
        if (name == "Text" && source.Trim() is "B: Board" or "B:Board" &&
            label.transform.parent?.name == "EnterButton" && label.transform.parent.parent?.name == "NearShipUI")
            return "NearShipUI/EnterButton/Text";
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

    // The command board is in world space. Apply the offsets in metres once
    // at Start, never during the periodic updates of the costs and stock.
    private static void LayoutCommandBoard(BaseCommandPanel __instance)
    {
        if (!Russian || !__instance || !__instance.VehicleName) return;
        try
        {
            var up = __instance.VehicleName.transform.up;
            var fields = new Il2CppSystem.Collections.Generic.List<TextMesh>();
            __instance.GetComponentsInChildren(true, fields);
            foreach (var label in fields)
            {
                if (!label || label.transform.childCount != 0) continue;
                string name = label.name;
                float shift = name switch
                {
                    "Line" when NativeUnity.MeshText(label) == "------------------" => -.0055f,
                    "ProductionResupply" => .016f,
                    "Fuel" when __instance.FuelProd && Mathf.Abs(Vector3.Dot(
                        label.transform.position - __instance.FuelProd.transform.position, up)) < .03f => .005f,
                    "ElectricityUsageNumbers" => .007f,
                    "ElectricityGeneratorCapacityNumbers" => -.003f,
                    "LandVehicleNameDisplay" => .003f,
                    "LandVehicleCostDisplay" => -.001f,
                    "LandVehicleFuelCostDisplay" => -.006f,
                    "Heliport" => .009f,
                    "HeliportVehicleNameDisplay" => .002f,
                    "HeliportVehicleCostDisplay" => -.003f,
                    "HeliportVehicleFuelCostDisplay" => -.01f,
                    "GarrisonRationsNeeded" => -.005f,
                    "Morale" => .006f,
                    "Training" => .011f,
                    _ => 0
                };
                // Only move a leaf with Transform, TextMesh and MeshRenderer.
                // Some other objects on this board handle player input.
                if (shift == 0 || !label.GetComponent<MeshRenderer>() || label.GetComponents<Component>().Length != 3)
                    continue;
                if (name == "Line")
                {
                    // This top-anchored separator has a full line of font
                    // height but only a 22 mm gap between stock and usage.
                    var scale = label.transform.localScale;
                    scale.y *= .58f;
                    label.transform.localScale = scale;
                }
                label.transform.position += up * shift;
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Не удалось расположить надписи командного пункта — {ex.Message}");
        }
    }

    private static void TranslateLandingZone(StrongholdControl __instance)
    {
        // A newly spawned landing zone can render its serialized "LZ" for
        // one frame before Start assigns the actual name through TextMesh.text.
        if (!Russian || !__instance) return;
        try
        {
            var label = __instance.BaseName;
            if (label && label.name == "BaseName" && NativeUnity.MeshText(label) == "LZ")
                TranslateMeshLabel(label, SceneName);
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Не удалось перевести подпись площадки высадки: {ex.Message}");
        }
    }

    private static void TranslateSensor(DetectionProbe __instance)
    {
        // The sensor's map label lives in a streamed base, outside Map. Its
        // proximity timer enables the label independently of the map button.
        if (!Russian || !__instance || !__instance.MapText) return;
        try
        {
            var label = __instance.MapText.GetComponent<TextMesh>();
            if (label && label.name == "MapSensorText") TranslateMeshLabel(label, SceneName);
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Не удалось перевести метку датчика при загрузке: {ex.Message}");
        }
    }

    internal static void CheckMesh(TextMesh? label, string scene)
    {
        if (!label || !label!.gameObject.activeInHierarchy)
            return;
        TranslateMeshLabel(label, scene);
    }

    private static void TranslateMeshLabel(TextMesh label, string scene)
    {
        var source = NativeUnity.MeshText(label);
        if (string.IsNullOrWhiteSpace(source))
            return;
        var name = label.name;
        var replacement = Locale.Translate(scene, name, source);
        if (replacement is not null && replacement != source)
        {
            NativeUnity.EnsureMeshFont(label, replacement);
            label.text = replacement;
        }
        // A change of berth resets the battleship caption's position while
        // its translated text remains unchanged.
        else if (name != "BattleshipUSSNewJersey") return;
        if (scene == "VietnamMain") MapLabelLayout.Apply(label);
    }

    private static void TranslateMesh(TextMesh __instance, ref string __0)
    {
        if (!Russian || !__instance || string.IsNullOrEmpty(__0))
            return;
        string scene = SceneName;
        string name = __instance.name;
        // StrongholdControl assigns the map caption at Start, including
        // designators such as A2 that do not need a text replacement.
        if (scene == "VietnamMain" && name == "BaseName") MapLabelLayout.Apply(__instance);
        var translation = Locale.Translate(scene, name, __0);
        if (translation is not null)
        {
            NativeUnity.EnsureMeshFont(__instance, translation);
            __0 = translation;
        }
    }

    private static void EnsureCyrillic(Text label, string text)
    {
        if (Cyrillic && !HasCyrillic(label.font, text))
            label.font = Cyrillic;
    }

    private static RectTransform? HudChild(Transform parent, string name)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            var child = parent.GetChild(i);
            if (child.name == name) return child.TryCast<RectTransform>();
        }
        return null;
    }

    // Positions are given in the 1920 × 1080 reference frame. Recompute from the current
    // centre instead of accumulating offsets when the game assigns a label repeatedly.
    private static void PlaceHud(Text label, RectTransform item, float? x = null, float? y = null, RectTransform? reference = null)
    {
        var canvas = label.canvas;
        if (!canvas || canvas.rootCanvas.renderMode == RenderMode.WorldSpace) return;
        var root = canvas.rootCanvas.transform.Cast<RectTransform>();
        var area = root.rect;
        reference ??= item;
        var center = root.InverseTransformPoint(reference.TransformPoint(reference.rect.center));
        float dx = x.HasValue ? area.xMin + area.width * x.Value / 1920 - center.x : 0;
        float dy = y.HasValue ? area.yMin + area.height * y.Value / 1080 - center.y : 0;
        if (Math.Abs(dx) + Math.Abs(dy) > .1f)
            item.position += root.TransformPoint(new Vector3(dx, dy, 0)) - root.TransformPoint(Vector3.zero);
    }

    internal static void ApplyFont(Text label, string name, string source, string translated)
    {
        EnsureCyrillic(label, translated);
        if (name == "CommanderNameText" && label.transform.parent?.name == "ValuesStats")
        {
            // The right-aligned Tab value has room to the left up to the
            // caption. Keep the rank and surname together on the same line.
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            FitTextWidth(label, translated, 448, 32);
            return;
        }
        if (name == "LMB_InteractHint" && label.transform.parent?.name == "Passport_ActiveCivilianUI")
        {
            // The aim hint can remain visible after the civilian's action bar opens.
            PlaceHud(label, label.rectTransform, y: 160);
            return;
        }
        if (name == WeaponSlot)
        {
            // Both quick bars use a 26-point starting size. Reset it on each weapon change.
            FitTextWidth(label, translated, label.rectTransform.rect.width - 8, 26);
            return;
        }
        // The supply point and the weapon crate can both show G. Leave the rank
        // and the line for giving a weapon to a squad member above this prompt.
        if (name == "DeviceText" && label.transform.parent is { } retrieve &&
            retrieve.name == "SupplyPointRetrieve" && retrieve.parent?.name == "KeyHintsUI")
        {
            // DeviceText is top-aligned. Its glyphs are 34 px above the rect centre.
            PlaceHud(label, retrieve.Cast<RectTransform>(), y: 550, reference: label.rectTransform);
            return;
        }
        if (name == "Province" && label.transform.parent?.name == "MapIconMissionDIst")
        {
            var rect = label.rectTransform;
            var parent = rect.parent.Cast<RectTransform>();
            float dy = parent.rect.center.y + 24 - parent.InverseTransformPoint(rect.TransformPoint(rect.rect.center)).y;
            if (Math.Abs(dy) > .1f)
                rect.anchoredPosition += new Vector2(0, dy);
        }
        if (name == "ProvinceNameHeaderText" && label.transform.parent?.name == "VillageMainUI")
        {
            FitTextWidth(label, translated, Math.Min(label.rectTransform.rect.width - 4, 408), 24);
            return;
        }
        if (name is "BaseName" or "ProvinceNameHeaderText" && label.transform.parent?.name == "BaseManageUI")
        {
            label.alignment = TextAnchor.MiddleCenter;
            PlaceHud(label, label.rectTransform, x: 376, y: name == "BaseName" ? 984 : 951);
            FitTextWidth(label, translated, Math.Min(label.rectTransform.rect.width - 6, 412),
                name == "BaseName" ? 29 : 20);
            return;
        }
        if (name == "Actions" && label.transform.parent is { } keys &&
            keys.name == "TunnelingKeyCodes" && keys.parent?.name == "ShovelUI_VCUI")
        {
            // Keep the entire tunnel legend above the K and U shovel buttons.
            var panel = keys.Cast<RectTransform>();
            panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 320);
            panel.anchoredPosition = new Vector2(730, 108);
            FitTextWidth(label, translated, 308, 34);
            return;
        }
        if (name == Catalog.BuildInfo && label.transform.parent?.name is "BuildUI_USA" or "BuildUI_VC")
        {
            var rect = label.rectTransform;
            // Both fields are scaled to 72%. At a VC garrison the rice
            // counter and the F7 button extend to x=1238. Keep those controls
            // in place and reserve the rightmost 510 px for the description.
            bool vc = label.transform.parent.name == "BuildUI_VC";
            if (vc)
            {
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 708);
                label.resizeTextMaxSize = label.fontSize;
                label.resizeTextMinSize = 26;
                label.resizeTextForBestFit = true;
            }
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 264);
            label.alignment = TextAnchor.UpperLeft;
            // Leave room above for a two-line operation offer (bottom at y=940).
            PlaceHud(label, rect, x: vc ? 1510 : null, y: 833);
            return;
        }
        if (name == "Text" && label.transform.parent is { } chute &&
            chute.name == "ParachuteKeyHint" && chute.parent?.name == "KeyHintsUI")
        {
            // The parachute prompt can coexist with the pilot's C, E and V.
            label.alignment = TextAnchor.MiddleCenter;
            PlaceHud(label, label.rectTransform, x: 936, y: 90);
            return;
        }
        if (name == "Base Command" && label.transform.parent?.parent?.name is "BuildUI_USA" or "BuildUI_VC")
        {
            label.alignment = TextAnchor.MiddleCenter;
            label.resizeTextForBestFit = false;
            label.fontSize = 19;
            PlaceHud(label, label.rectTransform, x: 1660, y: 134);
            return;
        }
        if (name is "BroadcastHintText" or "RadioVolumeHintText (1)" or "RadioVolumeHintText" &&
            label.transform.parent?.name == "SpeakerOnOffHint")
        {
            // Keep the speaker shortcuts within the margin left of the construction grid.
            bool chatter = name == "RadioVolumeHintText (1)";
            var rect = label.rectTransform;
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 148);
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, chatter ? 46 : 26);
            label.alignment = TextAnchor.MiddleCenter;
            PlaceHud(label, rect, x: 78, y: name == "BroadcastHintText" ? 231 : chatter ? 195 : 158);
            if (chatter)
            {
                label.resizeTextForBestFit = false;
                label.horizontalOverflow = HorizontalWrapMode.Wrap;
                label.fontSize = 17;
            }
            else FitTextWidth(label, translated, 144, 18);
            return;
        }
        if (name == "OperationText" && label.transform.parent is { } offer && offer.name == "OperationOfferUI")
        {
            // The bottom of the screen is shared by the loadout and the armourer's last row.
            // Anchor the complete prompt by its Y key, just below the weapon slots.
            var key = HudChild(offer, "KeyText");
            if (key)
            {
                var panel = offer.Cast<RectTransform>();
                panel.localScale = new Vector3(.58f, .58f, 1);
                PlaceHud(label, panel, x: 1340, y: 965, reference: key);
                FitTextWidth(label, translated, 530, 38);
            }
            return;
        }
        if (name is "RangeSettingText" or "MagnificationText" && label.transform.parent?.name == "SniperAllVietnamUI")
        {
            FitTextWidth(label, translated, Math.Min(label.rectTransform.rect.width - 4, 100), 16);
            return;
        }
        if (name == "SoldierDeathInjuryText" && label.transform.parent?.parent?.name == "SquadMembers")
        {
            var health = HudChild(label.transform.parent, "SquadHealth");
            if (health)
            {
                var caption = label.rectTransform;
                var parent = caption.parent;
                float current = parent.InverseTransformPoint(caption.TransformPoint(caption.rect.center)).y;
                float target = parent.InverseTransformPoint(health!.TransformPoint(health.rect.center)).y + 28;
                if (Math.Abs(target - current) > .1f)
                    caption.anchoredPosition += new Vector2(0, target - current);
            }
        }
        if (name == "Action" && label.transform.parent is { } level && level.name == "LevelButton" &&
            level.parent?.name is "ShovelUI_USA" or "ShovelUI_VCUI")
        {
            PlaceHud(label, level.Cast<RectTransform>(), x: 1185, y: 65);
            FitTextWidth(label, translated, label.rectTransform.rect.width - 4, 24);
            return;
        }
        if (name == "ModInfoText" && label.transform.parent?.name is "Mod4" or "Mod5" &&
            label.transform.parent.parent?.name == "ArmourerMenu_MainUI")
        {
            label.alignment = TextAnchor.MiddleCenter;
            PlaceHud(label, label.rectTransform, x: 1480);
            return;
        }
        if (name == "HealthText" && label.transform.parent?.name == "Personal")
        {
            FitTextWidth(label, translated, label.rectTransform.rect.width - 6, 22);
            return;
        }
        if (name == "VehicleHPValue" && label.transform.parent?.parent?.name is "WrenchUI" or "WeldToolUI")
        {
            PlaceHud(label, label.rectTransform, y: 24);
            return;
        }
        if (name == "Text" && label.transform.parent is { } brake && brake.name == "BrakeHint" &&
            brake.parent?.name == "OperateTankUI")
        {
            PlaceHud(label, brake.Cast<RectTransform>(), x: 510, reference: label.rectTransform);
            return;
        }
        // A vehicle can be parked beside the boarding point of an ATC.
        // Both proximity prompts stay active until the next distance check.
        if (name == "Text" && label.transform.parent is { } enter && enter.name == "EnterButton" &&
            enter.parent?.name == "NearTankUI")
        {
            PlaceHud(label, enter.Cast<RectTransform>(), x: 575, reference: label.rectTransform);
            FitTextWidth(label, translated, label.rectTransform.rect.width - 6, 26);
            return;
        }
        if (name == "Text" && label.transform.parent is { } gate && gate.name == "BowGateATC" &&
            gate.parent?.name == "SailingUI")
        {
            // Keep G, F and E on the same row with separate button areas.
            var button = gate.Cast<RectTransform>();
            button.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 264);
            PlaceHud(label, button, x: 528, y: 30, reference: label.rectTransform);
            FitTextWidth(label, translated, 256, 24);
            return;
        }
        if (name == "Text" && label.transform.parent is { } shipButton &&
            ((shipButton.name == "ChangeTurretButton" && shipButton.parent?.name == "SailingUI") ||
             (shipButton.name == "ExitButton" && shipButton.parent?.name == "AnkerButton" &&
              shipButton.parent.parent?.name == "SailingUI")))
        {
            FitTextWidth(label, translated, label.rectTransform.rect.width - 6, 24);
            return;
        }
        if (name == "ShipTypeNameText" && label.transform.parent?.name == "ShipInfoUI")
        {
            FitTextWidth(label, translated, Math.Min(label.rectTransform.rect.width - 6, 378), 36);
            return;
        }
        if (name == "NearShipUI/EnterButton/Text" ||
            name == "Text" && (label.transform.parent?.parent?.name == "BottomButtonKeys" ||
            (label.transform.parent?.name is "EnterButton" or "LiftDoorgunEnterButton" &&
             label.transform.parent.parent?.name is "NearAircraftUI_Off" or "NearShipUI") ||
            (label.transform.parent?.name is "SoldiersEnterButton" or "SoldiersExitButton" &&
             label.transform.parent.parent?.name is "OperateTankUI" or "ShipInfoUI")))
        {
            // The boarding and disembarking shortcuts share a single column.
            FitTextWidth(label, translated, label.rectTransform.rect.width - 6, 26);
            return;
        }
        if (name is "SecArmamentNameText" or "MainArmamentNameText" or "AirToAirArmamentNameText" &&
            label.transform.parent?.parent?.name == "OperateAirPlaneUI")
        {
            FitTextWidth(label, translated, Math.Min(label.rectTransform.rect.width - 4, 98), 18);
            return;
        }
        if ((name == "KeyhintFireText" && label.transform.parent?.name == "AirToAirButton") ||
            (name == "KeyhintText" && label.transform.parent?.name is "BombButton" or "RocketButton"))
        {
            // Reserve the top row for Ctrl and multi-digit counts (150 on the UH-1C).
            var rect = label.rectTransform;
            rect.anchorMin = new Vector2(rect.anchorMin.x, .5f);
            rect.anchorMax = new Vector2(rect.anchorMax.x, .5f);
            rect.pivot = new Vector2(rect.pivot.x, .5f);
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, 0);
            label.alignment = TextAnchor.MiddleLeft;
            FitTextWidth(label, translated, label.rectTransform.rect.width - 2, 18);
            return;
        }
        if (name is "ChannelNameText" or "FrequencyText" && label.transform.parent?.name == "OperateRadioUI")
        {
            FitTextWidth(label, translated, label.rectTransform.rect.width - 6, 28);
            return;
        }
        if (name is "DisplayText" or "DisplayTextLine2" or "DisplayTextLine3" or "DisplayTextLine4" or "DisplayTextLine5" or "DisplayColorText")
        {
            // Keep the queue between the player stats and the weapon slots.
            const int width = 700;
            var rect = label.rectTransform;
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            if (name == "DisplayColorText")
            {
                label.alignment = TextAnchor.MiddleCenter;
                PlaceHud(label, rect, y: 1024);
            }
            else
            {
                // Reserve the top for the color alert. The parent panels already step down by 30.
                int row = name == "DisplayText" ? 0 : name[^1] - '1';
                rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, 406 - 8 * row);
            }
            FitTextWidth(label, translated, width - 12, name == "DisplayColorText" ? 28 : 26);
            return;
        }
        if (name is "SkillGainLine1" or "SkillGainLine2" or "SkillGainLine3" or "SkillGainLine4" or "SkillGainLine5"
            && label.transform.parent?.name == "Reposition")
        {
            // Both queues share the same label names. XP starts at 600 px, skills at 320 px.
            PlaceGain(label, translated, name[^1] - '1');
            return;
        }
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
        if (name == "NoRegionUnloadRAMdisclaimerText" && label.transform.parent?.parent?.name == "SettingsGeneralPage2")
        {
            // Leave room for descenders in both region settings above the RAM notes.
            var rect = label.rectTransform;
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, -338);
        }
        if (name is "TerrainCratersText" or "TreeDestructionText" or "DayNightText" or "PreLoadRegions"
            or "FullScreenSettingText" or "ViewDistModifier" or "NonStopMusicText" or "LessArtilleryText"
            or "InvertedFlightControlsText" or "InvertedYaxisFlightControlsText"
            or "InvertedInfantryControlsText" or "YawRollFlightControlsText" &&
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
        if (name == "Text" && source == "Guidebook" && label.transform.parent?.name == "VietnamGameGuidebookButton")
        {
            // Reserve the bottom of the button for «(в разработке)».
            label.resizeTextForBestFit = false;
            label.fontSize = 29;
            var rect = label.rectTransform;
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, 9);
            return;
        }
        if (!label.resizeTextForBestFit && label.fontSize >= 12 && label.verticalOverflow == VerticalWrapMode.Truncate)
        {
            label.resizeTextMaxSize = label.fontSize;
            label.resizeTextMinSize = Math.Max(10, label.fontSize * 3 / 4);
            label.resizeTextForBestFit = true;
        }
        if (name is "SkillGainLine1" or "SkillGainLine2" or "SkillGainLine3" or "SkillGainLine4" or "SkillGainLine5" && label.resizeTextForBestFit)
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

    private static GameObject? buildPanel;

    private static (GameObject Panel, RectTransform Label, Vector2 Position, Vector3 Scale)? passportHeadline;

    // A village can change hands just as the passport opens. Reserve the strip
    // above the document even if the announcement has not yet been activated.
    private static void MoveHeadlineAbovePassport(Text header, GameObject panel)
    {
        var quick = QuickTextUI.Instance;
        if (!quick || !quick.QuickHeadlineTextDisplay) return;
        var rect = quick.QuickHeadlineTextDisplay.rectTransform;
        passportHeadline = (panel, rect, rect.anchoredPosition, rect.localScale);
        // The original 1600 px field fits into 640 px between the village and equipment.
        rect.localScale *= .4f;
        PlaceHud(header, rect, x: 960, y: 945);
    }

    internal static void CheckPassportClosed()
    {
        if (passportHeadline is not { } saved || (saved.Panel && saved.Panel.activeInHierarchy)) return;
        passportHeadline = null;
        if (!saved.Label) return;
        saved.Label.anchoredPosition = saved.Position;
        saved.Label.localScale = saved.Scale;
    }

    // Keep XP below the price labels. Skill gains fit in two rows between
    // the item bar and the carry prompt, clear of the base and province names.
    private static void PlaceGain(Text label, string value, int row)
    {
        var rect = label.rectTransform;
        bool xp = rect.rect.width >= 500;
        if (!xp) rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 380);
        if (buildPanel && buildPanel!.activeInHierarchy)
        {
            rect.anchoredPosition = xp
                ? new Vector2((row % 3 - 1) * 410 - 25, 74 - row / 3 * 26)
                : new Vector2(405 + row % 2 * 222, -930 - row / 2 * 30);
            FitTextWidth(label, value, xp ? 392 : 204, 20);
        }
        else
        {
            rect.anchoredPosition = xp ? new Vector2(0, 195 - 38 * row) : new Vector2(40, -200 - 36 * row);
            FitTextWidth(label, value, rect.rect.width - 12, xp ? 28 : 25);
        }
    }

    // Either queue can already be visible when the menu opens or closes.
    private static void RefreshGains()
    {
        var xp = XPUI.Instance;
        var skill = SkillsUI.Instance;
        if (xp) Refresh(xp.XpGainLine1, xp.XpGainLine2, xp.XpGainLine3, xp.XpGainLine4, xp.XpGainLine5);
        if (skill) Refresh(skill.SkillGainLine1, skill.SkillGainLine2, skill.SkillGainLine3, skill.SkillGainLine4);

        static void Refresh(params Text[] labels)
        {
            for (int i = 0; i < labels.Length; i++)
                if (labels[i] && labels[i].isActiveAndEnabled)
                    PlaceGain(labels[i], labels[i].text, i);
        }
    }

    internal static void CheckBuildClosed()
    {
        if (buildPanel is null || (buildPanel && buildPanel.activeInHierarchy)) return;
        buildPanel = null;
        RefreshGains();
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
        Plugin.CheckBuildClosed();
        Plugin.CheckPassportClosed();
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
