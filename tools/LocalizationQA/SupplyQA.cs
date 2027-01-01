using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class QaStep
{
    // Only show the weapon HUD hierarchy. Never select a weapon or write to the inventory.
    // The full and abbreviated magazine counters are distinct in Update 63.
    [HideFromIl2Cpp]
    private IEnumerable<float> CheckWeaponHud()
    {
        var supply = WeaponSupplyUI.Instance;
        if (supply)
        {
            Preview("hud.pickup.ak", supply.WeaponSupplyDisplayUI,
                (supply.WeaponToPickupName, "pickup AK47"), (supply.WeaponToDropName, "drop AKM"));
            Preview("hud.pickup.ak47", supply.WeaponSupplyDisplayUI,
                (supply.WeaponToPickupName, "pickup AK-47"), (supply.WeaponToDropName, "drop PPSh-41"));
        }
        var w = WeaponManager.Instance;
        var hud = WeaponsUI.Instance;
        if (w && hud)
        {
            var slots = new[] { (hud.MainWeapText, w.MainWeaponNamesShort), (hud.SecWeapText, w.SecondaryWeaponNamesShort),
                (hud.SidearmText, w.SidearmNamesShort), (hud.MeleeWeapText, w.MeleeWeaponsNamesShort),
                (hud.GrenadeText, w.HandGrenadeNamesShort) };
            foreach (var (label, names) in slots)
            {
                if (!label || !label.isActiveAndEnabled) { Gap("hud.slot", "Скрыта кнопка оружия."); continue; }
                string original = label.text;
                string slot = label.transform.parent.name;
                try
                {
                    for (int i = 1; i < names.Count; i++)
                    {
                        if (string.IsNullOrWhiteSpace(names[i])) continue;
                        label.text = names[i];
                        Inspect($"hud.slot.{slot}.{i}", true, label.transform);
                        if (label.cachedTextGenerator.lineCount != 1)
                            Gap("hud.slot." + slot, "Перенос подписи «" + label.text + "».");
                    }
                }
                finally { label.text = original; }
                yield return 0;
            }
        }
        var seen = new HashSet<string>();
        int measured = 0;
        foreach (var obj in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Text>(), true))
        {
            if (!obj || obj.name != "DurabilityText") continue;
            var wear = obj.TryCast<Text>();
            if (!wear) continue;
            var panel = wear!.transform.parent;
            if (!panel || panel.name is not ("MGTextUI" or "Texts")) continue;
            Text? magazines = null;
            for (int i = 0; i < panel.childCount; i++)
            {
                var child = panel.GetChild(i);
                if (child.name is "MagsLeftText" or "MagazinesLeftText") magazines = child.GetComponent<Text>();
            }
            // Under-barrel launchers, bayonets and charges have unused counter objects.
            // Only exercise fields the game would display with the panel active.
            if (!magazines || !wear.gameObject.activeSelf || !magazines!.gameObject.activeSelf) continue;
            var hidden = new List<GameObject>();
            var root = panel;
            while (root && root.name != "ToolsWeapons_WeaponsUI")
            {
                if (!root.gameObject.activeSelf) hidden.Add(root.gameObject);
                root = root.parent;
            }
            if (!root || !root.gameObject.activeInHierarchy) continue;
            string previous = wear.text, oldMags = magazines.text;
            string id = "hud.weapon." + panel.parent.parent.name + "." + panel.parent.name + "." + magazines.name;
            try
            {
                for (int i = hidden.Count-1; i >= 0; i--) hidden[i].SetActive(true);
                if (!wear.isActiveAndEnabled || !magazines.isActiveAndEnabled) continue;
                wear.text = "100%";
                magazines.text = "IIIIIII";
                Inspect(id, true, panel);
                seen.Add(magazines.name);
                measured++;
            }
            finally
            {
                wear.text = previous;
                magazines.text = oldMags;
                foreach (var item in hidden) item.SetActive(false);
            }
            if (measured % 10 == 0) yield return 0;
        }
        Note($"Проверено панелей прочности и магазинов {measured}.");
        foreach (string field in new[]{"MagsLeftText", "MagazinesLeftText"})
            if (!seen.Contains(field)) Gap("hud.weapon", "Нет доступной панели " + field);
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> CheckSupply()
    {
        var arm = ArmourerUI.Instance?.ArmourerMainUI;
        if (arm)
        {
            bool active = arm!.activeSelf;
            try
            {
                arm.SetActive(true);
                yield return .12f;
                WorldPanel("equipment.armourer", arm, !active);
                var labels = new Il2CppSystem.Collections.Generic.List<Text>();
                arm.GetComponentsInChildren(false, labels);
                var visible = new List<Text>();
                foreach (var t in labels) if (t && t.isActiveAndEnabled) visible.Add(t);
                foreach (string title in new[]{"Чистка и смазка:", "Расширение газоотвода:",
                    "Усиленная возвратная пружина:", "Самодельный дульный тормоз:", "Увеличенный магазин (самодельный):"})
                    if (!visible.Any(t => t.text == title)) Gap("equipment.armourer", "Нет подписи «" + title + "».");
                int pairs = 0;
                foreach (var t in visible.Where(t => t.name == "TimeToCompleteText"))
                {
                    var cost = visible.FirstOrDefault(c => c.name == "CostText" && c.transform.parent == t.transform.parent);
                    if (!cost) continue;
                    var pos = cost!.rectTransform.TransformPoint(new Vector3(cost.rectTransform.rect.xMin, 0, 0));
                    var rect = t.rectTransform;
                    float distance = rect.InverseTransformPoint(pos).x - rect.rect.xMin - t.preferredWidth;
                    if (distance < 8) Gap("equipment.armourer", $"Близко к цене {t.text} ({distance:F1} пикс.).");
                    pairs++;
                }
                Note($"Оружейник, проверено пар времени и цены {pairs}");
                if (pairs != 5) Gap("equipment.armourer", "Нужны пять пар времени и цены.");
            }
            finally { arm.SetActive(active); }
        }
        else Gap("equipment.armourer", "Нет панели оружейника.");

        var s = WeaponSupplyUI.Instance;
        var w = WeaponManager.Instance;
        int rifle = -1;
        if (w)
            for (int i = 1; i < w.MainWeaponNames.Count; i++)
                if (w.MainWeaponNames[i] == "Mosin Nagant") { rifle = i; break; }
        if (s && w && rifle > 0 && w.MainWeapon >= 0 && w.MainWeapon < w.MainWeaponNames.Count &&
            !s.WeaponSupplyDisplayUI.activeSelf)
        {
            var pickup = s.WeaponToPickupName;
            var drop = s.WeaponToDropName;
            var rank = s.ReqRank;
            string p = pickup.text, d = drop.text, r = rank.text;
            bool rankOn = rank.gameObject.activeSelf;
            try
            {
                s.MainWeaponUI(rifle);
                s.SetReqRank(Vc ? 0 : 1);
                WorldPanel("equipment.rifle", s.WeaponSupplyDisplayUI, true);
                Require(pickup.text == "Подобрать: Винтовка Мосина" && drop.text.StartsWith("Бросить: "),
                    "Подбор оружия " + pickup.text + " / " + drop.text);
                if (!Vc && !rank.text.StartsWith("Требуемое звание: ")) Gap("equipment.rank", rank.text);
                var retrieve = KeyHintsUI.Instance?.SupplyPointRetrieveHint;
                var squad = s.SquadMemberWeaponSuppyHint;
                if (retrieve && squad)
                {
                    bool wasShown = retrieve!.activeSelf, squadShown = squad.activeSelf;
                    try
                    {
                        retrieve.SetActive(true);
                        squad.SetActive(true);
                        if (retrieve.activeInHierarchy && squad.activeInHierarchy)
                            Inspect("equipment.rifleAndPoint", true);
                        else Gap("equipment.rifleAndPoint", "Не видны обе подсказки G и выдача оружия бойцу.");
                    }
                    finally
                    {
                        squad.SetActive(squadShown);
                        retrieve.SetActive(wasShown);
                    }
                }
                s.SetReqRank(0);
                s.BuyMainWeaponUI(rifle, 425, 250);
                WorldPanel("equipment.exchange", s.WeaponSupplyDisplayUI, true);
                Require(pickup.text == "Купить: Винтовка Мосина за 425 $" &&
                    drop.text.StartsWith("Продать: ") && drop.text.EndsWith(" за 250 $"),
                    "Цены оружия " + pickup.text + " / " + drop.text);
                foreach (int sale in new[]{25, 50})
                {
                    drop.text = "Sell for " + sale + "$";
                    WorldPanel("equipment.noTradeIn." + sale, s.WeaponSupplyDisplayUI, true);
                    Require(drop.text == $"Продать за {sale} $", "Цена без модели оружия " + drop.text);
                }
                s.BuyAmmoUI();
                WorldPanel("equipment.ammo", s.WeaponSupplyDisplayUI, true);
                Require(pickup.text == "Купить патроны за 40 $", "Покупка патронов " + pickup.text);
                // Use both action labels without equipping the named item or changing the player's loadout.
                void Models(string category, Il2CppSystem.Collections.Generic.List<string> names)
                {
                    for (int i = 0; i < names.Count; i++)
                    {
                        string name = names[i];
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        pickup.text = "pickup " + name;
                        drop.text = "drop " + name;
                        WorldPanel($"equipment.model.{category}.{i}", s.WeaponSupplyDisplayUI, true);
                        if (!pickup.text.StartsWith("Подобрать: ") || !drop.text.StartsWith("Бросить: "))
                            Gap("equipment.model." + category, name + " → " + pickup.text + " / " + drop.text);
                    }
                }
                Models("primary", w.MainWeaponNames);
                Models("secondary", w.SecondaryWeaponNames);
                Models("sidearm", w.SidearmNames);
                Models("melee", w.MeleeWeaponsNames);
                Models("grenade", w.HandGrenadeNames);
                for (int i = 1; i < w.PassiveEquipmentNames.Count && i < w.PassiveEquipmentWeight.Count &&
                     i < w.PassiveEquipmentInfo.Count && i < w.PassiveEquipment.Count; i++)
                {
                    string name = w.PassiveEquipmentNames[i];
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    string details = w.PassiveEquipmentWeight[i] + " Kg " + w.PassiveEquipmentInfo[i];
                    Note($"Снаряжение {i}, «{name}», «{details}».");
                    pickup.text = "pickup " + name;
                    drop.text = details;
                    WorldPanel("equipment.accessory." + i, s.WeaponSupplyDisplayUI, true);
                    string caption = pickup.text;
                    Require(caption.StartsWith("Подобрать: ") && drop.text.Contains(" кг · ") &&
                        !drop.text.Any(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z'), "Остался английский текст " + caption + " / " + drop.text);
                    pickup.text = "Drop " + name;
                    drop.text = "";
                    WorldPanel("equipment.discard." + i, s.WeaponSupplyDisplayUI, true);
                    string item = caption.Substring("Подобрать: ".Length);
                    Require(pickup.text == "Бросить: " + item, "Разные названия при выдаче и сбросе " + name);
                    var message = QuickTextUI.Instance;
                    if (message)
                    {
                        var line = message.QuickTextDisplay;
                        var messagePanel = message.QuickTextDisplayUI;
                        string oldMessage = line.text;
                        bool active = messagePanel.activeSelf;
                        try
                        {
                            messagePanel.SetActive(true);
                            foreach (var (ending, expected) in new[]{(" picked up", "Подобрано: " + item),
                                (" dropped!", "Выброшено: " + item + "!")})
                            {
                                line.text = name + ending;
                                WorldPanel($"equipment.item.{i}." + (ending == " picked up" ? "pickup" : "drop"), messagePanel, true);
                                Require(line.text == expected, "Разные названия в окне выдачи и сообщении " + line.text);
                            }
                        }
                        finally { line.text = oldMessage; messagePanel.SetActive(active); }
                    }
                }
            }
            finally
            {
                s.CancelInvoke("WeaponSupplyUIOff");
                s.WeaponSupplyDisplayUI.SetActive(false);
                pickup.text = p;
                drop.text = d;
                rank.text = r;
                rank.gameObject.SetActive(rankOn);
            }
        }
        else Gap("equipment.exchange", "Нет свободной панели выдачи или нужного оружия.");
        yield return 0;

        var q = QuickTextUI.Instance;
        if (q)
        {
            int n = 0;
            foreach (string source in new[]{"Cleaning and lubrication in progress...", "Armourer Mod. Completed!",
                "Armourer Service Complete", "Modification in progress...", "Cleaning Weapon (Don't move)...",
                "Cleaning Failed! (Don't move)", "Cleaning Successful!", "No Main Weapon to mod!", "Weapon not ready yet",
                "Building is too far from base", "Retrieve existing Supply Point or wait", "12 Soldiers reporting for duty",
                "Not enough rations for more troops!", "Tunnel Entrance built", "Requested vehicle has arrived",
                "Can't place AT3 yet", "Civ. Clothes: No main & sec. weap!"})
                Preview("equipment.supplyEvent" + ++n, q.QuickTextColorDisplayUI, (q.QuickTextColorDisplay, source));
            Preview("equipment.received", q.QuickHeadlineTextDisplayUI, (q.QuickHeadlineTextDisplay, "Modified weapon received!"));
            int notice = 0;
            foreach (string source in new[]{"Helipad is blocked!", "Other vehicle is blocking area!", "Not enough fuel",
                "Reinforcement points too low", "Reinforcements are not ready yet", "Reinforcement points -110",
                "Fuel -16", "Land Vehicles: Crew", "Land Vehicles: No Crew", "Requested helicopter has arrived",
                "Tunnel Exit built", "Tunnel section built", "Drop more supplies in area", "Use squad to carry supplies",
                "Too close to existing base", "Can't repair that", "Destroying structure..."})
                Preview("equipment.build.notice" + ++notice, q.QuickTextDisplayUI, (q.QuickTextDisplay, source));
            foreach (string source in new[]{"Helipad needed", "Repair Pad needed", "No supplies to drop", "FLOODING!"})
                Preview("equipment.build.notice" + ++notice, q.QuickTextColorDisplayUI, (q.QuickTextColorDisplay, source));
        }
        yield return 0;

        var b = BuildVietnamUI.Instance;
        var menu = BuildUI.Instance;
        var root = GameMainUI.Instance.BuildUI;
        if (!b || !menu || !root || menu.Build_USA_UI.activeSelf || menu.Build_VC_UI.activeSelf)
        {
            Gap("equipment.details", "Меню стройки занято или отсутствует.");
            yield break;
        }
        var panel = Vc ? menu.Build_VC_UI : menu.Build_USA_UI;
        var info = Vc ? b.buildInfoTextVC : b.buildInfoText;
        var hint = Vc ? b.BuildInfoKeyHintVC : b.BuildInfoKeyHint;
        bool wasRoot = root.activeSelf, wasPanel = panel.activeSelf, wasHint = hint.activeSelf, wasInfo = info.gameObject.activeSelf;
        string previous = info.text, previousUS = b.buildInfoText.text;
        int pages = Vc ? 2 : 3, changes = 0;
        try
        {
            root.SetActive(true);
            panel.SetActive(true);
            b.UpdateSuppliesUI();
            // VC receives the already translated text from the US field.
            // Test the longest description before any plain English fallback
            // can initialise the size of the second field.
            b.BuildInfo(Vc ? 123 : 66);
            yield return .12f;
            PreviewOperationOffer(panel, "equipment.build.firstHint");
            // Read the same descriptions as Alt + click. The VC-only buttons
            // with a "VC" suffix go straight to placement and have no hint.
            var m = BuildManagerVietnam.Instance;
            var examined = new HashSet<int>();
            for (; changes < pages; changes++)
            {
                var ids = SupplyButtons(panel).Keys.Where(k => k.StartsWith("BuildButton"))
                    .Select(k => int.TryParse(k.Substring("BuildButton".Length), out int n) ? n : -1)
                    .Where(n => n > 0 && n < m.BuildPrefabs.Count && n < m.BuildHints.Count)
                    .OrderBy(n => n);
                foreach (int choice in ids)
                {
                    if (!examined.Add(choice)) continue;
                    b.BuildInfo(choice);
                    yield return .06f;
                    string id = "equipment.buildInfo" + choice;
                    Inspect(id, true, panel.transform);
                    if (!info.isActiveAndEnabled || !info.text.Any(c => c >= 0x400 && c <= 0x4ff))
                        Gap(id, "Не подтверждено описание на русском. " + info.text);
                }
                menu.ChangeBuildMenuPage();
            }
            Note($"На {pages} страницах строительства проверено описаний — {examined.Count}.");
            changes = 0;
            menu.ChangeBuildMenuPage();
            changes++;
            b.BuildInfo(Vc ? 107 : 66);
            yield return .12f;
            WorldPanel("equipment.commandPost", panel, true);
            Require(info.isActiveAndEnabled && info.text.Contains("Командный пункт"), "Описание командного пункта " + info.text);
            if (!Vc)
            {
                menu.ChangeBuildMenuPage();
                changes++;
                b.BuildInfo(88);
                yield return .12f;
                WorldPanel("equipment.details", panel, true);
            }
            if (q && !PlayerMotor.Instance.Swimming)
            {
                // The dry-land branch only displays a warning. Never spawn the building.
                if (Vc) b.BuildButtonVC12(); else b.BuildButton87();
                var warning = new[]{q.QuickTextDisplay, q.QuickTextLine2Display, q.QuickTextLine3Display,
                    q.QuickTextLine4Display, q.QuickTextLine5Display}.FirstOrDefault(t => t && t.isActiveAndEnabled &&
                        t.text == "Строить можно только в воде");
                if (warning) Inspect("equipment.waterWarning", true, warning!.transform.parent);
                else Gap("equipment.waterWarning", "Не видно предупреждения о строительстве на воде.");
            }
            else Gap("equipment.waterWarning", "Для проверки запрета строительства требуется суша.");
        }
        finally
        {
            while (changes > 0 && changes < pages) { menu.ChangeBuildMenuPage(); changes++; }
            info.text = previous;
            b.buildInfoText.text = previousUS;
            info.gameObject.SetActive(wasInfo);
            hint.SetActive(wasHint);
            panel.SetActive(wasPanel);
            root.SetActive(wasRoot);
        }
        foreach (float t in CheckBuildMessages(root, panel, b)) yield return t;
    }

    // Display sample lines only. Do not award experience, change the timers
    // of live messages, or take over a queue already in use.
    private IEnumerable<float> CheckBuildMessages(GameObject root, GameObject panel, BuildVietnamUI b, string id = "equipment.build.xp")
    {
        var xp = XPUI.Instance;
        var skill = SkillsUI.Instance;
        if (!xp || !skill) yield break;
        var lines = new[] {xp.XpGainLine1, xp.XpGainLine2, xp.XpGainLine3, xp.XpGainLine4, xp.XpGainLine5,
            skill.SkillGainLine1, skill.SkillGainLine2, skill.SkillGainLine3, skill.SkillGainLine4};
        float stop = Time.realtimeSinceStartup + 6f;
        while (lines.Any(t => t && t.gameObject.activeSelf) && Time.realtimeSinceStartup < stop) yield return .2f;
        if (lines.Any(t => !t || t.gameObject.activeSelf))
        {
            Gap(id, "Очередь сообщений об опыте или навыках занята.");
            yield break;
        }
        var previous = lines.Select(t => t.text).ToArray();
        bool wasRoot = root.activeSelf;
        try
        {
            lines[0].text = "Squad Kill 2XP";
            lines[0].gameObject.SetActive(true);
            lines[5].text = "репутации+";
            lines[5].gameObject.SetActive(true);
            yield return .12f;
            var before = new[] {lines[0].rectTransform.anchoredPosition, lines[5].rectTransform.anchoredPosition};
            Inspect(id + ".before", true);
            root.SetActive(true);
            panel.SetActive(true);
            b.UpdateSuppliesUI();
            for (int i = 1; i < lines.Length; i++)
            {
                if (i == 5) continue;
                lines[i].text = i < 5 ? "Squad Kill " + (i + 2) + "XP" : "Aim skill+";
                lines[i].gameObject.SetActive(true);
            }
            yield return .12f;
            Inspect(id + ".during", true);
            panel.SetActive(false);
            root.SetActive(wasRoot);
            yield return .12f;
            Inspect(id + ".after", true);
            Require(lines[0].rectTransform.anchoredPosition == before[0] &&
                lines[5].rectTransform.anchoredPosition == before[1],
                "Не восстановлены позиции сообщений после закрытия строительства.");
        }
        finally
        {
            panel.SetActive(false);
            root.SetActive(wasRoot);
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i].gameObject.SetActive(false);
                lines[i].text = previous[i];
            }
        }
    }
}
