using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class QaStep
{
    // Keep actions that affect the session after all read-only observations.
    [HideFromIl2Cpp]
    private IEnumerable<float> World()
    {
        Require(GameManager.Instance.Faction == (Vc ? 2 : 1), "В мир загружена другая сторона.");
        var main = GameMainUI.Instance;
        Require(main && PlayerMotor.Instance && ProvinceManager.Instance.ActiveProvince > 0,
            "Интерфейс и персонаж ещё не загружены.");
        Note($"Провинция {ProvinceManager.Instance.ActiveProvince}, род войск {GameManager.Instance.ArmyBranchUS}");

        if (Want("hud") || Want("equipment"))
            foreach (float t in CheckWeaponHud()) yield return t;
        if (Want("player"))
        {
            foreach (float t in PausePages(main)) yield return t;
            foreach (float t in CharacterPages()) yield return t;
        }
        if (Want("combat"))
        {
            Inspect("combat.hud");
            foreach (float t in CombatPages(main)) yield return t;
        }
        if (Want("combat") || Want("world"))
            foreach (float t in ObjectivesPages()) yield return t;
        if (Want("equipment"))
        {
            foreach (float t in EquipmentPages(main)) yield return t;
        }
        if (Want("world"))
        {
            foreach (float t in TradePages()) yield return t;
        }
        // A mission may arrive while the other screens are being checked.
        if (Want("missions") || Want("world"))
        {
            foreach (float t in MissionAndMap(main)) yield return t;
        }
        bool transport = Want("river") || Want("air") || Want("service");
        if (Want("combat") || Want("equipment") || Want("world") || transport)
        {
            // Only the disposable campaign may exercise actions that can grant achievements.
            // Suspend the game's own statistics integration, restore it before normal shutdown.
            CheckProfile();
            var integration = SteamManager.s_instance;
            bool connected = integration && integration.m_bInitialized;
            try
            {
                if (connected) integration.m_bInitialized = false;
                Require(!SteamManager.Initialized, "Не удалось изолировать игровую статистику.");
                Note("Действия в тестовой кампании. Запись достижений и статистики игры отключена.");
                // FolderControl activates the equipment at the spawn point in batches.
                // Wait for this to settle before the first order or interaction.
                float until = Time.realtimeSinceStartup + 24f;
                int stable = 0;
                while (stable < 3 && Time.realtimeSinceStartup < until)
                {
                    yield return .65f;
                    if (SupplyObjects<FolderControl>().Any(f => f.PlayerInArea && f.toggleRoutine != null)) stable = 0;
                    else stable++;
                }
                if (Want("combat"))
                {
                    foreach (float t in CheckLiveOrders()) yield return t;
                    foreach (float t in CheckMapOrders()) yield return t;
                    if (!PlayerStats.Instance.PlayerIsDead && !GameManager.Instance.Paused)
                    {
                        if (QuickTextUI.Instance.QuickTextLine5DisplayUI.activeSelf) yield return 2.8f;
                        foreach (float t in LiveSupport()) yield return t;
                        if (Vc) foreach (float t in LiveBaseRadio(PlayerMotor.Instance.transform.position)) yield return t;
                        if (Vc && RadioUI.Instance && RadioUI.Instance.OperateRadioVC_UI.activeInHierarchy)
                            yield return 2.4f;
                    }
                    else Gap("combat.live.support", "Персонажу недоступна рация после приказов.");
                }
                if (Want("equipment") || transport)
                    foreach (float t in CheckLiveTransport()) yield return t;
                if (Want("equipment"))
                {
                    // Give delayed game prompts time to clear between unrelated interactions.
                    if (QuickTextUI.Instance.QuickTextLine5DisplayUI.activeSelf ||
                        (ShipUI.Instance && ShipUI.Instance.NearBridgeUI.activeInHierarchy)) yield return 2.8f;
                    foreach (float t in CheckLiveSupply()) yield return t;
                }
                if (Want("world"))
                    foreach (float t in VisitVillage()) yield return t;
            }
            finally
            {
                if (connected && integration) integration.m_bInitialized = true;
            }
        }
    }

    private void WorldPanel(string id, GameObject panel, bool diagnostic = false)
    {
        if (!panel || !panel.activeInHierarchy)
        {
            Gap(id, "Панель не открылась.");
            return;
        }
        var labels = new Il2CppSystem.Collections.Generic.List<Text>();
        panel.GetComponentsInChildren(false, labels);
        foreach (var label in labels)
            if (label && label.isActiveAndEnabled && !string.IsNullOrWhiteSpace(label.text))
            {
                Inspect(id, diagnostic, diagnostic ? panel.transform : null);
                return;
            }
        Gap(id, "У открытой панели нет активных текстовых полей.");
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> PausePages(GameMainUI main)
    {
        if (GameManager.Instance.Paused || main.MenuUI.activeSelf)
        {
            Gap("player.pause", "При входе игра уже стояла на паузе.");
            yield break;
        }
        main.MenuButtonClick();
        yield return .2f;
        Require(GameManager.Instance.Paused && main.MenuUI.activeInHierarchy, "Не открылась пауза.");
        WorldPanel("player.pause", main.MenuUI);
        var settings = StartMenuControlVietnam.Instance;
        if (settings && settings.IngameMenuUI)
        {
            main.SettingsIngameMenuClick();
            yield return .15f;
            WorldPanel("player.settings", settings.IngameMenuUI);
            foreach (var (page, open) in new (string, Action)[] {
                ("general", settings.GeneralSettingsButtonClick),
                ("graphics", settings.GraphicsSettingsButtonClick),
                ("audio", settings.AudioSettingsButtonClick),
                ("controls", settings.ControlSettingsButtonClick)
            })
            {
                settings.SettingsSubBackButtonClick();
                open();
                yield return .15f;
                WorldPanel("player." + page, settings.IngameMenuUI);
            }
            settings.SettingsSubBackButtonClick();
            main.SettingsBackButtonClick();
        }
        else Gap("player.settings", "Не найдено меню настроек из паузы.");
        main.KeyMapOn();
        yield return .15f;
        WorldPanel("player.keys", main.KeyMapUI);
        main.MenuButtonClick();
        yield return .15f;
        WorldPanel("player.pauseReturn", main.MenuUI);
        main.MenuButtonClick();
        yield return .2f;
        Require(!main.MenuUI.activeInHierarchy && !GameManager.Instance.Paused, "Не удалось снять паузу.");
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> CharacterPages()
    {
        var ui = CharacterInfoUI.Instance;
        if (!ui || !ui.CharacterInfoMainUI || ui.CharacterInfoMainUI.activeSelf)
        {
            Gap("player.character", "Нет доступной закрытой панели персонажа.");
            yield break;
        }
        // PlayerUI handles I inline. Reproduce the UI sequence without sending keys.
        var pages = new[] { ui.CharacterInfoMainUI, ui.CharacterInfoGeneralUI, ui.CharacterInventoryUI,
            ui.CharacterInfoSkillsUI, ui.CharacterInfoSkillsUIp2, ui.CharacterInfoSkillsUIp3 };
        var state = pages.Select(p => p && p.activeSelf).ToArray();
        try
        {
            if (Vc) ui.UpdateCharacterInfoUIVC(); else ui.UpdateCharacterInfoUI();
            ui.CharacterInfoMainUI.SetActive(true);
            ui.CharacterInfoGeneralUI.SetActive(true);
            yield return .2f;
            WorldPanel("player.character", ui.CharacterInfoGeneralUI, true);
            ui.UpdateInventoryUSAUI();
            ui.CharacterInventoryUI.SetActive(true);
            yield return .2f;
            WorldPanel("player.inventory", ui.CharacterInventoryUI, true);
            ui.UpdateCharacterSkillsUI_USA();
            ui.CharacterInventoryUI.SetActive(false);
            ui.CharacterInfoSkillsUI.SetActive(true);
            for (int i = 3; i < pages.Length; i++)
            {
                if (i != 3) ui.SkillsNextPage();
                yield return .15f;
                WorldPanel("player.skills" + (i - 2), pages[i], true);
            }
        }
        finally
        {
            for (int i = 0; i < pages.Length; i++)
                if (pages[i]) pages[i].SetActive(state[i]);
        }
    }

    // Keep diagnostic controls visible for one layout pass only. Sending UI events to
    // inactive objects can request support, start construction or actually buy goods.
    [HideFromIl2Cpp]
    private void Preview(string id, GameObject? panel, params (Text label, string source)[] samples)
    {
        if (!panel)
        {
            Gap(id, "Панель не найдена в текущей сцене.");
            return;
        }
        bool active = panel!.activeSelf;
        var saved = new List<(Text label, string value)>();
        try
        {
            if (!active) panel.SetActive(true);
            foreach (var (label, source) in samples)
            {
                if (!label || !label.isActiveAndEnabled)
                {
                    Gap(id + ".value", "Не видно поля для строки «" + source + "».");
                    continue;
                }
                saved.Add((label, label.text));
                label.text = source;
                Require(source.All(char.IsDigit) ? label.text == source :
                    label.text.Any(c => c >= 'А' && c <= 'я' || c == 'ё' || c == 'Ё'),
                    $"Нет перевода {id} / {label.name} для «{source}».");
            }
            WorldPanel(id, panel, true);
        }
        finally
        {
            foreach (var (label, value) in saved) label.text = value;
            if (!active) panel.SetActive(false);
        }
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> ObjectivesPages(bool revisit = false)
    {
        var objectives = ObjectivesUI.instance;
        if (!objectives || !objectives.ObjectivesMainUI || objectives.ObjectivesMainUI.activeSelf)
        {
            if (Want("combat")) Gap("combat.objectives", "Нет доступной панели Tab.");
            if (Want("world")) Gap("world.provinces", "Не удалось открыть список провинций в Tab.");
            yield break;
        }
        var panel = objectives.ObjectivesMainUI;
        if (ProvinceManager.Instance.ActiveProvince == 0)
        {
            Gap("world.objectives", "За пределами Южного Вьетнама Tab не открывает сводку.");
            yield break;
        }
        try
        {
            panel.SetActive(true);
            objectives.UpdateUI(ProvinceManager.Instance.ActiveProvince);
            yield return .2f;
            WorldPanel(revisit ? "world.objectives.reopen" : Want("combat") ? "combat.objectives" : "world.objectives", panel, true);
            if (Want("world") && !revisit)
            {
                ProvinceNames(objectives);
                foreach (string strength in new[] {"Very Weak", "Weak", "Average", "Strong", "Very Strong", "Massive"})
                    Preview("world.strength." + strength, panel, (objectives.EnemyStrength, strength));
                Preview("world.supplies.unknown", panel, (objectives.EnemySupplies, "Unknown"),
                    (objectives.LocalSuppliesUS, "Unknown"), (objectives.Commander, "unknown"));
                if (!Vc)
                {
                    Preview("world.commander.player", panel, (objectives.Commander, "(you)"));
                    Preview("world.commander.rank", panel, (objectives.Commander, "Sergeant First Class Montgomery"));
                }
            }
        }
        finally { panel.SetActive(false); }
    }

    private void ProvinceNames(ObjectivesUI objectives)
    {
        var title = objectives.ProvinceName;
        if (!title || !title.isActiveAndEnabled)
        {
            Gap("world.provinces", "Заголовок провинции скрыт.");
            return;
        }
        // Test actual in-game names on the same label without moving the player.
        string original = title.text;
        var names = ProvinceManager.Instance.ProvinceNames;
        int checkedCount = 0;
        try
        {
            // During a region transition the game can refresh an already open
            // panel with an empty place name. It still appends the suffix.
            title.text = " Province";
            Require(title.text == "Провинция", "В Tab остался английский заголовок без названия.");
            Inspect("world.province.empty", true, title.transform);
            for (int i = 0; i < names.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(names[i])) continue;
                title.text = names[i] + " Province";
                Require(title.text.StartsWith("Провинция ", StringComparison.Ordinal) &&
                    !title.text.Any(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z'),
                    $"В заголовке Tab нет перевода для {names[i]}.");
                Inspect("world.province" + i, true, title.transform);
                checkedCount++;
            }
        }
        finally { title.text = original; }
        Note($"Заголовки провинций в Tab, диагностика — {checkedCount}.");
        if (checkedCount != 44) Gap("world.provinces", $"В Update 63 ожидается 44 названия, проверено {checkedCount}.");
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> CombatPages(GameMainUI main)
    {

        var squad = SquadUI.Instance;
        if (squad && main.ChargeButton && main.FollowButton)
        {
            var top = new[] { squad.SubMenuF1Button, squad.SubMenuF2Button, squad.SubMenuF3Button,
                main.ChargeButton.gameObject, main.FollowButton.gameObject };
            var state = top.Select(p => p && p.activeSelf).ToArray();
            try
            {
                foreach (var p in top) if (p) p.SetActive(false);
                Preview("combat.orders1", squad.SubMenuF1);
                Preview("combat.orders2", squad.SubMenuF2);
                Preview("combat.orders3", squad.SubMenuF3);
            }
            finally
            {
                for (int i = 0; i < top.Length; i++)
                    if (top[i]) top[i].SetActive(state[i]);
            }
        }
        else Gap("combat.orders", "Нет панели отделения.");
        yield return 0;
        var radio = RadioUI.Instance;
        if (radio)
        {
            if (Vc)
            {
                Preview("combat.radio", radio.OperateRadioVC_UI);
                Preview("combat.squadRadio", radio.OperateSquadRadioNVAVC_UI);
            }
            else
            {
                var manager = RadioManager.Instance;
                if (manager && manager.ActiveRadioChannel >= 0 && manager.ActiveRadioChannel < manager.ChannelNames.Count)
                    Preview("combat.radio", radio.OperateRadioUI,
                        (radio.FrequencyText, "Freq. (MHz): " + manager.Frequency.ToString("0.0")),
                        (radio.ChannelNameText, manager.ChannelNames[manager.ActiveRadioChannel]));
                else Gap("combat.radio", "У рации нет активного канала.");
                Preview("combat.emergency", radio.OperatePilotEmergencyRadioANPRC90UI);
                Preview("combat.naval", radio.OperateNavalRadioUI);
                Preview("combat.helicopter", radio.OperateHelicopterRadioUI);
                Preview("combat.airplane", radio.OperateAirplaneRadioUI);
            }
        }
        else Gap("combat.radio", "Не найден интерфейс рации.");
        foreach (float t in CheckOrders()) yield return t;
        var q = QuickTextUI.Instance;
        if (q)
        {
            Preview("combat.notification", q.QuickTextDisplayUI, (q.QuickTextDisplay, "Order Sent"));
            Preview("combat.color", q.QuickTextColorDisplayUI, (q.QuickTextColorDisplay, "No magazines left!"));
        }
        Gap("combat.events", "Проверить реальные сообщения о снабжении, потерях, наградах и погоде.");
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> EquipmentPages(GameMainUI main)
    {
        foreach (float t in CheckSupply()) yield return t;
        var supply = WeaponSupplyUI.Instance;
        var weapons = WeaponManager.Instance;
        if (supply && weapons && weapons.MainWeapon >= 0 && weapons.MainWeapon < weapons.MainWeaponNames.Count)
            Preview("equipment.pickup", supply.WeaponSupplyDisplayUI,
                (supply.WeaponToPickupName, "pickup Mosin Nagant"),
                (supply.WeaponToDropName, "drop " + weapons.MainWeaponNames[weapons.MainWeapon]));
        else Gap("equipment.pickup", "У персонажа нет доступного основного оружия.");
        if (supply)
            Preview("equipment.pickup.ppsh", supply.WeaponSupplyDisplayUI,
                (supply.WeaponToPickupName, "pickup PPSh-41"), (supply.WeaponToDropName, "drop PPSh"));
        yield return 0;
        var tank = TankUI.Instance;
        if (tank) Preview("equipment.tank", tank.OperateTankUI,
            (tank.HP, "HP : 300"), (tank.FuelOil, "Fuel : 44"),
            (tank.AmmoChangeDownName, "APDS"), (tank.AmmoChangeUpName, "WP"),
            (tank.MainGunAmmoChangeDownCountText, "14"), (tank.MainGunAmmoChangeUpCountText, "8"),
            (tank.MainGunAmmoCountText, "32"));
        else Gap("equipment.tank", "Нет панели управления танком.");
        var ship = ShipUI.Instance;
        // ShipCrewTextOBS is unused by ShipInfoUIUpdate in Update 63.
        if (ship) Preview("equipment.ship", ship.ShipInfoUI,
            (ship.ShipTypeName, "Armored Troop Carrier"), (ship.ShipHP, "96 HP"), (ship.ShipThrottle, "Throttle: 100%"));
        else Gap("equipment.ship", "Нет панели управления судном.");
        var air = AirplaneUI.Instance;
        if (air) Preview("equipment.air", air.AirplaneOperateUI,
            (air.FuelText, "Fuel: 68"), (air.ThrottleText, "Throttle: 85"), (air.AltitudeText, "Altitude: 1200"),
            (air.AirspeedText, "Speed: 420"), (air.HPText, "HP: 370"));
        else Gap("equipment.air", "Нет панели управления самолётом.");
        foreach (float t in CheckTransport()) yield return t;
        yield return 0;
        var build = BuildVietnamUI.Instance;
        var menu = BuildUI.Instance;
        if (!build || !menu || !main.BuildUI)
        {
            Gap("equipment.build", "Нет меню строительства.");
            yield break;
        }
        var panel = Vc ? menu.Build_VC_UI : menu.Build_USA_UI;
        bool parentActive = main.BuildUI.activeSelf;
        bool panelActive = panel.activeSelf;
        try
        {
            main.BuildUI.SetActive(true);
            panel.SetActive(true);
            build.UpdateSuppliesUI();
            // Return to the first page without selecting a construction site.
            for (int i = 1; i <= (Vc ? 2 : 3); i++)
            {
                yield return .12f;
                WorldPanel("equipment.build" + i, panel, true);
                if (!Vc && i == 2) CheckBroadcastHint(true);
                menu.ChangeBuildMenuPage();
            }
        }
        finally
        {
            panel.SetActive(panelActive);
            main.BuildUI.SetActive(parentActive);
        }
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> TradePages()
    {
        var passport = PassportUI.Instace;
        if (passport)
        {
            var panel = Vc ? passport.InteractionVC_MainUI : passport.InteractionUS_MainUI;
            var hint = passport.LMB_Interact_Hint;
            bool active = panel.activeSelf, visible = hint && hint.activeSelf;
            try
            {
                panel.SetActive(true);
                if (hint) hint.SetActive(true);
                WorldPanel("world.interaction", panel.transform.parent.gameObject, true);
            }
            finally
            {
                if (hint) hint.SetActive(visible);
                panel.SetActive(active);
            }
            if (passport.DogUI)
                Preview("world.dog.stats", passport.DogUI, (passport.Courage, "Courage:  100"),
                    (passport.Strength, "Strength: 100"), (passport.Combat, "Combat:   100"),
                    (passport.Intelligence, "Intelli.: 100"));
            if (KeyHintsUI.Instance && KeyHintsUI.Instance.DogInteractHint)
                Preview("world.dog.hint", KeyHintsUI.Instance.DogInteractHint);
        }
        else Gap("world.interaction", "Нет окна взаимодействия.");
        var shop = ShopkeeperUI.Instance;
        if (shop)
        {
            if (shop.ShopkeeperMainUI.activeInHierarchy)
                WorldPanel("world.trade", shop.ShopkeeperMainUI);
            Preview("world.price", shop.ShopkeeperMainUI, (shop.ShopkeeperText, "Buy Buy Coffee 3$"));
        }
        else Gap("world.trade", "Нет окна торговца.");
        var rations = RationSubMenuUI.Instance;
        if (rations && rations.SubMenuTexts.Count >= 2 && !rations.SubMenuMainUI.activeSelf)
            Preview("world.rations", rations.SubMenuMainUI, (rations.SubMenuTexts[0], "Beer"),
                (rations.SubMenuTexts[1], "Aspirin"));
        PreviewCampaignMessages();
        Gap("world.services", "Проверить продажу добытого товара, банковские операции, услуги и уход за собакой при их доступности.");
        yield return 0;
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> MissionAndMap(GameMainUI main)
    {
        var mission = MissionUI.Instance;
        var control = MissionControlManager.Instance;
        bool check = Want("missions") && mission && control && mission.MissionOpenUI && !mission.MissionOpenUI.activeSelf;
        if (Want("missions") && !check)
            Gap("missions.current", "Окно задания отсутствует или уже открыто.");
        if (check)
        {
            mission.MissionButtonClick();
            yield return .25f;
            WorldPanel("missions.current", mission.MissionOpenUI);
            Note($"Тип задания {control.CurrentMissionType}, принято {control.MissionStanding}");
            if (!control.MissionStanding)
                Gap("missions.active", "В текущей карьере нет активного задания. Дождаться приказа и открыть задание.");
            if (mission.MissionOpenUI.activeSelf) mission.MissionButtonClick();
        }
        if (main.MapUI.activeSelf)
        {
            Gap(Want("world") ? "world.map" : "missions.map", "Карта уже была открыта.");
            yield break;
        }
        main.MapButtonClick();
        yield return .5f;
        WorldPanel(Want("world") ? "world.map" : "missions.map", main.MapUI);
        if (Want("world"))
        {
            ReadPlaceNames("open");
            var camera = CameraManager.Instance.CameraMap;
            var scale = camera.orthographicSize;
            if (scale >= 800f)
            {
                main.MapZoomIn();
                yield return .35f;
                ReadPlaceNames("zoom");
                main.MapZoomOut();
                yield return .35f;
                Require(Mathf.Abs(camera.orthographicSize - scale) < .1f, "Карта не вернулась к исходному масштабу.");
            }
            yield return 1.5f;
            ReadPlaceNames("settled");
        }
        if (check && control.MissionStanding)
        {
            if (mission.MapIconMissionDist && mission.MapIconMissionDist.isActiveAndEnabled &&
                !string.IsNullOrWhiteSpace(mission.MapIconMissionDist.text))
                Note("Расстояние на карте " + mission.MapIconMissionDist.text);
            else Gap("missions.distance", "На карте нет расстояния до текущей цели.");
        }
        if (main.MapUI.activeSelf) main.MapButtonClick();
        yield return .3f;
        Require(!main.MapUI.activeSelf, "Карта не закрылась.");
        if (check)
        {
            mission.MissionButtonClick();
            yield return .2f;
            WorldPanel("missions.reopen", mission.MissionOpenUI);
            if (mission.MissionOpenUI.activeSelf) mission.MissionButtonClick();
            if (mission.OperationsButton && mission.OperationsButton.activeInHierarchy &&
                OperationsManager.Instance && OperationsManager.Instance.ActiveOperation)
            {
                mission.OperationButtonClick();
                yield return .2f;
                WorldPanel("missions.operation", mission.OperationOpenUI);
                if (mission.OperationOpenUI.activeSelf) mission.OperationButtonClick();
            }
            else Gap("missions.operation", "Нет доступного плана операции.");
            Gap("missions.outcome", "В кампании проверить новый приказ, отказ, прогресс, исходы задания и награду.");
        }
        if (Want("world"))
            Gap("world.regions", "Карта проверяет текущий регион. Отдельно проверить остальные регионы и переходы.");
    }
}
