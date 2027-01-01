using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class QaStep
{
    // The test may spend supplies in the disposable session only. Never send Steam stats.
    private static bool SupplyOffline() => SteamManager.s_instance && !SteamManager.s_instance.m_bInitialized;

    private static IEnumerable<T> SupplyObjects<T>() where T : MonoBehaviour
    {
        foreach (var obj in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<T>(), false))
        {
            var value = obj.TryCast<T>();
            if (value && value!.isActiveAndEnabled) yield return value;
        }
    }

    private static Dictionary<string,Button> SupplyButtons(GameObject panel)
    {
        var result = new Dictionary<string,Button>();
        var buttons = new Il2CppSystem.Collections.Generic.List<Button>();
        panel.GetComponentsInChildren(false, buttons);
        foreach (var button in buttons)
        {
            if (!button || !button.isActiveAndEnabled || !button.interactable) continue;
            var calls = button.onClick?.m_PersistentCalls?.m_Calls;
            if (calls == null) continue;
            foreach (var call in calls)
                if (call != null && !string.IsNullOrEmpty(call.m_MethodName))
                    result[call.m_MethodName] = button;
        }
        return result;
    }

    private IEnumerable<float> CheckLiveSupply()
    {
        var p = PlayerMotor.Instance;
        var w = WeaponManager.Instance;
        if (!p || !w || GameManager.Instance.Paused || p.Flying || p.Sailing || p.DrivingTank ||
            p.Swimming || p.POWWeaponsTaken || p.Eating || p.Mounted || PlayerStats.Instance.PlayerIsDead ||
            ChatBot.Instance.Chatting || w.HealingBandage.activeSelf || w.CleaningKitInUse ||
            RationSubMenuUI.Instance.SubMenuMainUI.activeSelf || MedicalSubMenuUI.Instance.SubMenuMainUI.activeSelf)
        {
            Gap("equipment.live", "Игроку сейчас недоступна смена оружия на суше.");
            yield break;
        }
        Note($"Снабжение, основное оружие {w.MainWeapon}, репутация {SkillManager.Instance.Reputation}, " +
             $"Steam отключён {SupplyOffline()}, карьера {GameManager.Instance.CareerMode}");
        foreach (float t in SupplyConstruction()) yield return t;
        if (p.PlayerInTunnel || PlayerStats.Instance.PlayerIsDead) yield break;

        var ui = CharacterInfoUI.Instance;
        if (SupplyOffline() && w.MainWeapon > 0 && ui && !ui.CharacterInfoMainUI.activeSelf)
        {
            // PlayerUI.Update handles I, I and K inline. No direct writes to the condition or skills.
            if (GameManager.Instance.UnionFaction) ui.UpdateCharacterInfoUIVC(); else ui.UpdateCharacterInfoUI();
            ui.CharacterInfoMainUI.SetActive(true);
            ui.CharacterInfoGeneralUI.SetActive(true);
            yield return .12f;
            ui.UpdateInventoryUSAUI();
            ui.CharacterInventoryUI.SetActive(true);
            yield return .12f;
            WorldPanel("equipment.cleanInventory", ui.CharacterInventoryUI, true);
            ui.CharacterInfoMainUI.SetActive(false);
            ui.CharacterInventoryUI.SetActive(false);
            float condition = w.MainWeaponCurrentCondition;
            w.CleaningKitUse();
            Inspect("equipment.cleanStart");
            float end = Time.realtimeSinceStartup + 15;
            while (w.CleaningKitInUse && Time.realtimeSinceStartup < end) yield return .1f;
            Inspect("equipment.cleanEnd");
            Note($"Чистка, состояние {condition:F1} → {w.MainWeaponCurrentCondition:F1}. Сообщение {QuickTextUI.Instance.QuickTextColorDisplay.text}");
            if (w.CleaningKitInUse || QuickTextUI.Instance.QuickTextColorDisplay.text != "Оружие почищено!")
                Gap("equipment.cleanEnd", "Не подтверждено успешное завершение чистки.");
        }
        else Gap("equipment.clean", "Чистка требует оружия, закрытого инвентаря и отключённого Steam из-за достижения.");
        if (w.CleaningKitInUse) yield break;

        var origin = p.transform.position;
        var face = p.transform.rotation;
        try
        {
            foreach (float t in SupplyStation(origin)) yield return t;
            if (Env("WAIT_ARMOURER") == "1" && SkillManager.Instance.Reputation < 4)
                foreach (float t in SupplyEarnReputation()) yield return t;
            if (PlayerStats.Instance.PlayerIsDead) yield break;
            foreach (float t in SupplyArmourer(origin)) yield return t;
            // Let the return message expire before moving to a distant construction site.
            var headline = QuickTextUI.Instance.QuickHeadlineTextDisplayUI;
            float until = Time.realtimeSinceStartup + 6;
            while (headline && headline.activeInHierarchy && Time.realtimeSinceStartup < until) yield return .2f;
            bool delivery = Env("WAIT_DELIVERY") == "1";
            foreach (float t in SupplyOutpost(origin, delivery)) yield return t;
            if (PlayerStats.Instance.PlayerIsDead)
            {
                if (delivery) Gap("equipment.delivery", "До открытия панели командного пункта персонаж погиб.");
                yield break;
            }
            if (delivery)
                foreach (float t in CheckBaseDelivery(origin)) yield return t;
            else
                foreach (float t in SupplyCommand(origin)) yield return t;
        }
        finally
        {
            if (p && !p.PlayerInTunnel && !PlayerStats.Instance.PlayerIsDead)
            {
                p.transform.position = origin;
                p.transform.rotation = face;
                Note("Снабжение, возвращён персонаж к исходной позиции " + origin);
            }
        }
        yield return .15f;
    }

    // The proximity counter only includes soldiers within 50 m. The game spends
    // materials from the entire squad. Keep both measurements for the report.
    private static int ConstructionBalance(BuildManagerVietnam m)
    {
        int total = m.SuppliesCarriedPlayer;
        foreach (var soldier in SquadManager.Instance.SoldiersInPlayerSquad)
            if (soldier) total += soldier.ConstructionMaterials;
        foreach (var depot in m.SupplyDumpsNear)
            if (depot) total += depot.Supplies;
        if (BaseCommandManager.Instance) total += Mathf.RoundToInt(BaseCommandManager.Instance.BuildSuppliesStored);
        return total;
    }

    private IEnumerable<float> SupplyConstruction()
    {
        var w = WeaponManager.Instance;
        var m = BuildManagerVietnam.Instance;
        var ui = BuildVietnamUI.Instance;
        var menu = BuildUI.Instance;
        var root = GameMainUI.Instance.BuildUI;
        var panel = Vc ? menu.Build_VC_UI : menu.Build_USA_UI;
        var hints = Vc ? WeaponsUI.Instance.ShovelUI_VC : WeaponsUI.Instance.ShovelUI_USA;
        if (!m || !ui || !root || !panel || panel.activeInHierarchy || m.BuildVisualizer || w.ShovelInHands)
        {
            Gap("equipment.shovel", "Строительство уже открыто или недоступно.");
            yield break;
        }
        bool rootWasActive = root.activeSelf;
        w.AllWeaponsUnEquip();
        w.ShovelEquip();
        yield return .12f;
        if (!w.ShovelInHands || !hints.activeInHierarchy)
        {
            Gap("equipment.shovel", "Лопата не взята.");
            if (w.ShovelInHands) w.ShovelUnEquip();
            yield break;
        }
        WorldPanel("equipment.shovel", hints);
        int pages = Vc ? 2 : 3;
        int changes = 0;
        bool selected = false;
        bool command = false;
        try
        {
            // N has no separate handler in PlayerUI. Only its UI initialization is reproduced.
            root.SetActive(true);
            panel.SetActive(true);
            ui.StartCoroutine("MainTimer");
            ui.UpdateSuppliesUI();
            ui.BuildHintsUpdate();
            Note("Открытие меню N после взятия лопаты воспроизведено по PlayerUI. Кнопки вызываются только если активны.");
            for (int page = 0; page < pages; page++)
            {
                yield return .15f;
                var buttons = SupplyButtons(panel);
                Note($"Стройка, страница {page+1}, припасы {m.SuppliesNear}, кнопки " + string.Join(", ", buttons.Keys));
                WorldPanel("equipment.shovelPage" + page, panel, page == 0);
                int id = Vc ? 107 : 66;
                if (buttons.ContainsKey("BuildButton" + id))
                {
                    ui.BuildInfo(id);
                    yield return .1f;
                    WorldPanel("equipment.shovelCommand", panel);
                    command = true;
                }
                if (!PlayerMotor.Instance.Swimming && buttons.TryGetValue(Vc ? "BuildButtonVC12" : "BuildButton87", out var water))
                {
                    water.onClick.Invoke();
                    Inspect("equipment.shovelWater");
                }
                if (buttons.TryGetValue("ChangeBuildMenuPage", out var nextPage)) nextPage.onClick.Invoke();
                else { menu.ChangeBuildMenuPage(); Note("Переход между страницами через обработчик ChangeBuildMenuPage."); }
                changes++;
            }
            if (!command) Gap("equipment.shovelCommand", "Не нашлась клавиша командного пункта на открытых страницах.");
            yield return .1f;
            var candidates = SupplyButtons(panel);
            var first = Vc ? "BuildButtonVC1" : "BuildButton1";
            int expected = Vc ? 25 : 1;
            if (candidates.TryGetValue(first, out var sandbags) && m.SupplyCost.Count > expected)
            {
                int price = m.SupplyCost[expected], available = m.SuppliesNear;
                if (price > available || SupplyOffline())
                {
                    sandbags.onClick.Invoke();
                    yield return .15f;
                    Inspect("equipment.shovelSelection");
                    selected = true;
                    Note($"Выбрана постройка {m.ActiveBuildId}, нужно {price}, доступно {available}, макет {m.BuildVisualizer != null}");
                    if (m.ActiveBuildId == expected && m.BuildVisualizer && SupplyOffline() && !PlayerMotor.Instance.Swimming)
                    {
                        // Measure in one frame. Nearby soldiers can enter or leave the supply radius.
                        m.SupplyDumpsNearUpdate();
                        available = m.SuppliesNear;
                        int before = m.BuiltObjects.Count;
                        int stock = ConstructionBalance(m);
                        m.Build(m.ActiveBuildId);
                        int spent = stock - ConstructionBalance(m);
                        m.SupplyDumpsNearUpdate();
                        int remaining = m.SuppliesNear;
                        yield return .2f;
                        Inspect("equipment.shovelBuilt");
                        Note($"Построек {before} → {m.BuiltObjects.Count}, припасов рядом {available} → {remaining}, суммарно списано {spent}, цена {price}");
                        if (before + 1 != m.BuiltObjects.Count || spent != price)
                            Gap("equipment.shovelCost", "Число построек или списание не соответствует выбранной цене.");
                    }
                    else Gap("equipment.shovelCost", "Постройка недоступна, проверьте наличие припасов.");
                }
            }
            if (!selected) Gap("equipment.shovelCost", "Первая постройка недоступна или Steam может отправить статистику.");
            if (panel.activeSelf) ui.BuildBackButton();
            if (!PlayerMotor.Instance.Swimming && w.ShovelInHands)
            {
                foreach (float t in SupplyTunnelAndRepair(m)) yield return t;
                if (PlayerMotor.Instance.PlayerInTunnel || PlayerStats.Instance.PlayerIsDead || !w.ShovelInHands) yield break;
                foreach (float t in RepairExistingStructure(m)) yield return t;
                int carried = m.SuppliesCarriedPlayer;
                m.DropSupplies();
                Inspect("equipment.shovelDrop");
                Note($"Выгрузка H, у игрока было {carried}, стало {m.SuppliesCarriedPlayer}, сообщение {QuickTextUI.Instance.QuickTextColorDisplay.text}");
            }
        }
        finally
        {
            while (changes > 0 && changes < pages) { menu.ChangeBuildMenuPage(); changes++; }
            if (panel.activeSelf) ui.BuildBackButton();
            root.SetActive(rootWasActive);
            if (w.ShovelInHands) w.ShovelUnEquip();
        }
    }

    private IEnumerable<float> SupplyTunnelAndRepair(BuildManagerVietnam m)
    {
        var q = QuickTextUI.Instance;
        var messages = new[]{q.QuickTextDisplay, q.QuickTextLine2Display, q.QuickTextLine3Display,
            q.QuickTextLine4Display, q.QuickTextLine5Display};
        string Visible() => string.Join(" / ", messages.Where(t => t && t.isActiveAndEnabled).Select(t => t.text));
        if (PlayerTools.Instance.ActiveTool != 1 || !WeaponManager.Instance.ShovelInHands) yield break;
        var points = SupplyPointManager.Instance;
        var point = points?.refSupplyPoint;
        if (points is not null && points && point is not null && point && !point.Placed && !DeviceUI.Instance.DeviceMainUI.activeSelf &&
            (!Vc || !WeaponsUI.Instance.TunnelKeyHints.activeSelf))
        {
            if (Vc) points.PlaceSupplyPointVC(); else points.PlaceSupplyPointUSA();
            yield return .12f;
            Inspect("equipment.supplyPlaced");
            if (point.Placed && !point.playerNear && !DeviceUI.Instance.DeviceMainUI.activeSelf)
            {
                if (Vc) points.PlaceSupplyPointVC(); else points.PlaceSupplyPointUSA();
                Inspect("equipment.supplyRetry");
                Note("Повторная установка G, сообщения " + Visible());
            }
            float stop = Time.realtimeSinceStartup + 5;
            while (!point.playerNear && Time.realtimeSinceStartup < stop) yield return .1f;
            if (point.Placed && point.playerNear && KeyHintsUI.Instance.SupplyPointRetrieveHint.activeInHierarchy)
            {
                WorldPanel("equipment.supplyRetrieve", KeyHintsUI.Instance.SupplyPointRetrieveHint);
                if (Vc) points.RemoveSupplyPointVC(); else points.RemoveSupplyPointUSA();
                Note($"После возврата G пункт остаётся установленным {point.Placed}");
                if (point.Placed) Gap("equipment.supplyRetrieve", "Не удалось забрать пункт снабжения.");
            }
            else Gap("equipment.supplyRetrieve", "Игра не показала подсказку возврата пункта.");
        }
        else Gap("equipment.supplyPlaced", "Установка пункта снабжения G сейчас недоступна.");
        // PlayerUI.WeaponChangeUI uses K for a repair ray from the current viewpoint.
        m.RepairRaycast();
        Inspect("equipment.repairAttempt");
        Note("Ремонт K, видимые сообщения " + Visible());
        yield return .12f;
        m.RepairRaycast();
        Inspect("equipment.repairCooldown");
        Note("Повтор ремонта K, видимые сообщения " + Visible());
        if (!Vc) yield break;
        var dig = TunnelBuild.Instance;
        var net = TunnelManager.Instance;
        if (!GameManager.Instance.UnionFaction || !dig || !dig.isActiveAndEnabled || !net ||
            net.ActiveTunnelEntrance || PlayerMotor.Instance.PlayerInTunnel)
        {
            Gap("equipment.tunnel", "Сейчас нельзя начать новый тоннель.");
            yield break;
        }
        // Mirror the J precondition from TunnelBuild.Update. Never move an existing entrance.
        foreach (var entrance in net.TunnelEntrances)
            if (entrance && (dig.transform.position - entrance.transform.position).sqrMagnitude < 64f)
            {
                Gap("equipment.tunnel", "Рядом уже есть вход в тоннель.");
                yield break;
            }
        yield return 2.6f;
        if (!dig || !dig.isActiveAndEnabled || PlayerTools.Instance.ActiveTool != 1 ||
            net.ActiveTunnelEntrance || PlayerStats.Instance.PlayerIsDead || GameManager.Instance.Paused)
        {
            Gap("equipment.tunnel", "Состояние персонажа изменилось до начала прокладки.");
            yield break;
        }
        m.SupplyDumpsNearUpdate();
        int before = m.SuppliesNear, entrances = net.TunnelEntrances.Count;
        dig.BuildTunnelEntrance();
        Inspect("equipment.tunnelStart");
        Note($"Вход в тоннель J, припасы {before}, сообщения {Visible()}");
        if (before < 25)
        {
            Gap("equipment.tunnel", "Для завершения входа нужно 25 ед. припасов.");
            yield break;
        }
        float deadline = Time.realtimeSinceStartup + 14;
        while (net.TunnelEntrances.Count == entrances && Time.realtimeSinceStartup < deadline) yield return .15f;
        m.SupplyDumpsNearUpdate();
        Inspect("equipment.tunnelEnd");
        Note($"Входов {entrances} → {net.TunnelEntrances.Count}, припасы {before} → {m.SuppliesNear}, сообщения {Visible()}");
        if (net.TunnelEntrances.Count != entrances + 1 || !Visible().Contains("Вход в тоннель готов"))
            Gap("equipment.tunnel", "Завершение работ или уведомление не подтверждено.");
        else
            foreach (float t in TunnelPassage(dig, net, net.TunnelEntrances[entrances])) yield return t;
    }

    private GameObject? supplyEntrance;

    // Let the new entrance's own proximity timer expose E. Do not assign
    // the active section, force an exit or edit the player's tunnel state.
    private IEnumerable<float> TunnelPassage(TunnelBuild dig, TunnelManager net, GameObject entrance)
    {
        var ui = TunnelUI.Instance;
        var p = PlayerMotor.Instance;
        var w = WeaponManager.Instance;
        bool Ready() => SupplyOffline() && p && !p.Flying && !p.Sailing && !p.DrivingTank &&
            !GameManager.Instance.Paused && !PlayerStats.Instance.PlayerIsDead && !p.POWWeaponsTaken;
        if (!entrance || !ui || !Ready() || !w || !dig.LastTunnelSection) yield break;
        float deadline = Time.realtimeSinceStartup + 6;
        while (Ready() && (net.ActiveTunnelEntrance != entrance || !ui.EnterTunnelHint.activeInHierarchy) &&
            Time.realtimeSinceStartup < deadline) yield return .15f;
        if (!Ready() || net.ActiveTunnelEntrance != entrance || !ui.EnterTunnelHint.activeInHierarchy)
        {
            Gap("equipment.tunnel.enter", "У построенного тоннеля не видна подсказка входа E.");
            yield break;
        }
        WorldPanel("equipment.tunnel.enter", ui.EnterTunnelHint);
        dig.EnterTunnel();
        yield return .4f;
        if (!Ready() || !p.PlayerInTunnel)
        {
            Gap("equipment.tunnel.enter", "Спуск по E не подтверждён.");
            yield break;
        }
        w.ShovelEquip();
        deadline = Time.realtimeSinceStartup + 6;
        while (Ready() && p.PlayerInTunnel && (!net.ActiveTunnelExit ||
            net.ActiveTunnelSection != dig.LastTunnelSection.gameObject) && Time.realtimeSinceStartup < deadline)
            yield return .15f;
        var keys = WeaponsUI.Instance.TunnelKeyHints;
        if (Ready() && p.PlayerInTunnel && w.ShovelInHands && keys.activeInHierarchy &&
            PlayerTools.Instance.ActiveTool == 1 && net.ActiveTunnelExit == entrance &&
            net.ActiveTunnelSection == dig.LastTunnelSection.gameObject && entrance.transform.position.y > 1f)
        {
            WorldPanel("equipment.tunnel.keys", keys);
            int before = net.TunnelSections.Count;
            float start = Time.time;
            dig.BuildTunnelSection();
            Inspect("equipment.tunnel.dig");
            deadline = Time.realtimeSinceStartup + 30;
            while (Ready() && p.PlayerInTunnel && net.TunnelSections.Count == before &&
                Time.time - start < 10 && Time.realtimeSinceStartup < deadline) yield return .15f;
            Inspect("equipment.tunnel.dug");
            Note($"Секции тоннеля по G, {before} → {net.TunnelSections.Count} за {Time.time - start:F1} с. " +
                string.Join(" / ", ActiveReplies()));
            if (net.TunnelSections.Count != before + 1 || !ActiveReplies().Contains("Участок тоннеля готов"))
                Gap("equipment.tunnel.dug", "Не подтверждены новая секция и уведомление.");
        }
        else Gap("equipment.tunnel.keys", "Нужны сухой участок, активная секция у лестницы и подсказки лопаты.");

        if (Ready() && p.PlayerInTunnel && net.ActiveTunnelExit == entrance && ui.ExitTunnelHint.activeInHierarchy)
        {
            WorldPanel("equipment.tunnel.exit", ui.ExitTunnelHint);
            dig.ExitTunnel();
            yield return .3f;
            if (Ready() && !p.PlayerInTunnel)
            {
                w.ShovelEquip();
                yield return .2f;
                Inspect("equipment.tunnel.outside");
                supplyEntrance = entrance;
                Note("Выход через лестницу E, лопата в руках " + w.ShovelInHands + ".");
                yield break;
            }
        }
        Gap("equipment.tunnel.exit", "Не удалось вернуться на поверхность по E.");
    }

    private static Vector3 SupplyInteractionCenter(Collider collider)
    {
        var box = collider.TryCast<BoxCollider>();
        return box ? collider.transform.TransformPoint(box!.center) : collider.transform.position;
    }

    private static bool AimRepair(Collider part, PlayerMotor p)
    {
        var head = p.HeadTransform;
        var center = SupplyInteractionCenter(part);
        // A 1.8 m offset often puts the ray inside a tent. Stand outside the
        // collider, then confirm the same three-metre ray that K actually uses.
        foreach (float distance in new[] {1.8f, 3f, 5f, 7f, 9f, 11f, 13f})
        {
            var position = center - head.forward * distance;
            if (!Physics.Raycast(position + head.forward * .35f, head.forward, out RaycastHit probe, 3f) ||
                probe.transform != part.transform) continue;
            p.transform.position += position - head.position;
            return Physics.Raycast(head.position + head.forward * .35f, head.forward, out RaycastHit hit, 3f) &&
                hit.transform == part.transform;
        }
        return false;
    }

    // Only try naturally damaged friendly structures in the current area. Verify what
    // the K ray will hit before calling the same method as the game.
    private IEnumerable<float> RepairExistingStructure(BuildManagerVietnam m)
    {
        const string id = "equipment.structureRepair";
        var p = PlayerMotor.Instance;
        var start = p.transform.position;
        var nearby = SupplyObjects<DestructionControl>().Where(d =>
            d.FactionOfStructure == GameManager.Instance.Faction && d.HP < d.startHP && d.HP > 0 &&
            (d.transform.position - start).sqrMagnitude <= 250f * 250f)
            .OrderBy(d => (d.transform.position - start).sqrMagnitude).Take(6).ToArray();
        if (nearby.Length == 0)
        {
            Gap(id, "В радиусе 250 м нет повреждённого сооружения своей стороны.");
            yield break;
        }
        try
        {
            foreach (var target in nearby)
            {
                if (!target || !target.isActiveAndEnabled) continue;
                var parts = new Il2CppSystem.Collections.Generic.List<Collider>();
                target.gameObject.GetComponentsInChildren(false, parts);
                foreach (var part in parts)
                {
                    if (!part || !part.enabled || !(part.CompareTag("Repair") || part.CompareTag("Destruct")) ||
                        !part.transform.parent || (part.transform.parent != target.transform &&
                        !(part.CompareTag("Repair") && part.transform.parent.parent == target.transform))) continue;
                    if (!AimRepair(part, p)) continue;
                    Note($"Подход к {target.name} для ремонта K, прочность {target.HP} из {target.startHP}.");
                    for (int i = 0; i < 5; i++)
                    {
                        if (m.repairCooldown || QuickTextUI.Instance.QuickTextLine4DisplayUI.activeSelf) yield return 2.6f;
                        if (!p || PlayerStats.Instance.PlayerIsDead || !part || !target || !part.enabled ||
                            !WeaponManager.Instance.ShovelInHands || !SupplyOffline() || GameManager.Instance.Paused) break;
                        if (!AimRepair(part, p)) break;
                        int before = ConstructionBalance(m);
                        float hp = target.HP;
                        m.RepairRaycast();
                        Inspect(id + i);
                        if (target.HP > hp)
                        {
                            int used = before - ConstructionBalance(m);
                            Note($"После ремонта {target.name}, прочность {hp} → {target.HP}, расход {used}. " + string.Join(" / ", ActiveReplies()));
                            OrdersMessage(id, "Сооружение отремонтировано");
                            if (used <= 0 || !ActiveReplies().Contains("Припасы −" + used))
                                Gap(id, "Не подтверждено уведомление о стоимости ремонта.");
                            yield break;
                        }
                        yield return .7f;
                    }
                    break;
                }
            }
            Gap(id, "Повреждённое сооружение найдено, но успешный ремонт не подтверждён.");
        }
        finally
        {
            if (p) p.transform.position = start;
        }
    }

    private IEnumerable<float> SupplyStation(Vector3 origin)
    {
        var p = PlayerMotor.Instance;
        var w = WeaponManager.Instance;
        var ui = WeaponSupplyUI.Instance;
        var all = SupplyObjects<WeaponSupply>().Where(x => x.MainWeapon && !x.DroppedWeapon && !x.RandomSupplyVC &&
            x.WeaponId != 30 && (x.Faction == 0 || x.Faction == GameManager.Instance.Faction)).ToArray();
        Note($"Оружие, активных точек {all.Length}, магазинов {all.Count(x => x.GunshopWeapon)}.");
        foreach (bool shop in new[]{true, false})
        {
            string key = shop ? "equipment.weaponShop" : "equipment.weaponCrate";
            var options = all.Where(x => x && x.GunshopWeapon == shop && !x.AmmoSupply &&
                x.WeaponId != w.MainWeapon && x.WeaponId > 0 && (x.transform.position - origin).sqrMagnitude <= 350f * 350f)
                .OrderBy(x => (GameManager.Instance.CareerMode ? x.RankRequiredCareerMode : x.RankRequired) > RankManager.Instance.PlayerRank)
                .ThenBy(x => (x.transform.position - origin).sqrMagnitude).Take(3).ToArray();
            bool reached = false;
            foreach (var x in options)
            {
                if (!x || !x.isActiveAndEnabled || !ui) continue;
                Note($"Подготовка {key}, перенос к существующей точке {x.name} за {(x.transform.position-origin).magnitude:F1} м, модель {x.WeaponId}");
                p.transform.position = x.transform.position + Vector3.up * .12f;
                yield return 0;
                yield return 0;
                var previous = SupplyPointManager.Instance?.refSupplyPoint;
                if (previous && previous!.isActiveAndEnabled && !previous.Placed &&
                    (p.transform.position - previous.transform.position).sqrMagnitude >= 9f)
                    previous.CheckPlayerNear();
                yield return 0;
                if (!x || !x.isActiveAndEnabled) continue;
                x.CheckPlayerNear();
                if (w.WeaponSupplyActive != x || !ui.WeaponSupplyDisplayUI.activeInHierarchy ||
                    ItemUI.Instance.ItemSearchUI.activeSelf || DeviceUI.Instance.DeviceMainUI.activeSelf) continue;
                reached = true;
                WorldPanel(key, ui.WeaponSupplyDisplayUI);
                int oldWeapon = w.MainWeapon;
                float money = CareerManager.Instance.Dollars;
                int requested = x.WeaponId;
                w.WeaponPickup();
                Inspect(key + "Result");
                Note($"Действие G, оружие {oldWeapon} → {w.MainWeapon}, деньги {money} → {CareerManager.Instance.Dollars}.");
                if (w.MainWeapon != requested) Gap(key + "Result", "Предмет доступен, обмен не подтверждён. Проверить звание и деньги.");
                break;
            }
            if (!reached) Gap(key, shop ? "Поблизости нет доступного оружейного магазина." : "Нет доступной выдачи основного оружия.");
            p.transform.position = origin;
            yield return .12f;
            if (w.WeaponSupplyActive) w.WeaponSupplyActive.CheckPlayerNear();
        }
    }

    // F2 → F6 is available after the squad has recorded 16 positions at 20 s intervals.
    // Wait for the game's cooldown. Never write the timer, the roster or reputation.
    private IEnumerable<float> SupplyEarnReputation()
    {
        var s = SquadManager.Instance;
        bool Ready() => SupplyOffline() && s && s.PlayerSquad && s.Squad && !GameManager.Instance.Paused &&
            !PlayerStats.Instance.PlayerIsDead && !PlayerMotor.Instance.POWWeaponsTaken && OrdersCount(_ => true) >= 4;
        if (!Ready()) { Gap("equipment.reputation", "Для отхода нужно боеспособное отделение."); yield break; }
        float stop = Time.realtimeSinceStartup + 450;
        Note($"Ожидание приказа об отходе, таймер {s.timeSinceFallBack}, бойцов {OrdersCount(_ => true)}.");
        while (Ready() && s.timeSinceFallBack <= 300 && SkillManager.Instance.Reputation < 4 &&
               Time.realtimeSinceStartup < stop) yield return 1f;
        if (SkillManager.Instance.Reputation >= 4) yield break;
        if (!Ready() || s.timeSinceFallBack <= 300 || s.FallBackPositions.Count == 0)
        {
            Gap("equipment.reputation", "Отход пока недоступен или отделение потеряло бойцов.");
            yield break;
        }
        float before = SkillManager.Instance.Reputation;
        foreach (float t in LiveSubmenu(2, "equipment.reputation", () =>
        {
            if (Ready() && s.timeSinceFallBack > 300 && s.FallBackPositions.Count > 0) s.FallBack();
        })) yield return t;
        Note($"Отход отделения, репутация {before} → {SkillManager.Instance.Reputation}, таймер {s.timeSinceFallBack}.");
        if (s.timeSinceFallBack > 0 || SkillManager.Instance.Reputation <= before)
            Gap("equipment.reputation", "Начисление репутации за отход не подтверждено.");
    }

    private IEnumerable<float> SupplyArmourer(Vector3 origin)
    {
        var p = PlayerMotor.Instance;
        var w = WeaponManager.Instance;
        var m = ArmourerManager.Instance;
        var sellers = SupplyObjects<ArmourerShopkeeper>().OrderBy(x => (x.transform.position - origin).sqrMagnitude).ToArray();
        Note($"Активных оружейников {sellers.Length}" + (sellers.Length == 0 ? "" : $", ближайший за {(sellers[0].transform.position-origin).magnitude:F1} м"));
        if (!m || sellers.Length == 0 || (sellers[0].transform.position-origin).magnitude > 1200 || m.CurrentMod != 0)
        {
            Gap("equipment.armourerLive", "В загруженной окрестности нет свободного оружейника.");
            yield break;
        }
        var npc = sellers[0];
        var next = npc.transform.position + npc.transform.forward * 1.8f + Vector3.up * .2f;
        Note("Подготовка, перенос к действующему оружейнику " + npc.name);
        p.transform.position = next;
        yield return 2.4f;
        if (!npc || !npc.NearPlayer || m.ActiveArmourer != npc || !ArmourerUI.Instance.ArmourerMainUI.activeInHierarchy ||
            p.Flying || p.DrivingTank || w.MainWeapon <= 0 || w.MainWeapon == 30)
        {
            Gap("equipment.armourerLive", "Оружейник не открыл окно или нет подходящего оружия.");
            yield break;
        }
        WorldPanel("equipment.armourerLive", ArmourerUI.Instance.ArmourerMainUI);
        bool upgrade = SkillManager.Instance.Reputation >= 4;
        int weapon = w.MainWeapon;
        float rep = SkillManager.Instance.Reputation;
        if (upgrade) m.WeaponMod2(); else m.WeaponMod1();
        Inspect("equipment.armourerStart");
        Note($"Услуга {m.CurrentMod}, репутация {rep} → {SkillManager.Instance.Reputation}, оружие в работе {m.MainWeaponBeingModded}.");
        if (m.MainWeaponBeingModded != weapon || m.CurrentMod == 0)
        {
            Gap("equipment.armourerStart", "Заказ не принят.");
            yield break;
        }
        if (!upgrade) Gap("equipment.armourerUpgrade", "Меньше 4 ед. репутации, выбрана бесплатная чистка.");
        else if (m.CurrentMod != 2 || rep - SkillManager.Instance.Reputation != 4f)
            Gap("equipment.armourerUpgrade", "Не подтверждено списание 4 ед. репутации за расширение газоотвода.");
        // Stay just outside the interaction radius. A simulated shopkeeper may unload at the spawn point.
        var waiting = npc.transform.position + npc.transform.forward * 7f + Vector3.up * .25f;
        p.transform.position = waiting;
        float start = Time.time;
        float end = Time.realtimeSinceStartup + 65;
        while (!m.WeaponIsReady && Time.realtimeSinceStartup < end && !PlayerStats.Instance.PlayerIsDead) yield return .2f;
        Note($"Ожидание оружейника {Time.time-start:F1} с игрового времени, готово {m.WeaponIsReady}, продавец доступен {npc && npc.isActiveAndEnabled}, игрок погиб {PlayerStats.Instance.PlayerIsDead}.");
        if (m.WeaponIsReady)
        {
            Inspect("equipment.armourerFinish");
            if (upgrade)
            {
                Note($"До выдачи, доработка № 2 готова {m.ModificationsReady.Contains(2)}, множитель темпа стрельбы {w.ModRateOfFireFactor}.");
                if (!m.ModificationsReady.Contains(2))
                    Gap("equipment.armourerFinish", "В списке выполненных работ нет расширения газоотвода.");
            }
        }
        if (m.WeaponIsReady && !PlayerStats.Instance.PlayerIsDead)
        {
            p.transform.position = npc && npc.isActiveAndEnabled ? npc.transform.position + npc.transform.forward * 1.8f + Vector3.up * .2f : next;
            float pickupEnd = Time.realtimeSinceStartup + 5;
            while (m.CurrentMod != 0 && Time.realtimeSinceStartup < pickupEnd) yield return .1f;
            Inspect("equipment.armourerReturn");
            Note($"Возврат оружия {w.MainWeapon}, заказ {m.CurrentMod}, сообщение {QuickTextUI.Instance.QuickHeadlineTextDisplay.text}");
        }
        if (m.CurrentMod != 0 || w.MainWeapon != weapon) Gap("equipment.armourerReturn", "Заказ не завершён или оружие не выдано.");
        else if (upgrade)
        {
            Note($"Расширение газоотвода, доработка № 2 установлена {w.ArmourerMods.Contains(2)}, множитель темпа стрельбы {w.ModRateOfFireFactor}.");
            if (!w.ArmourerMods.Contains(2) || w.ModRateOfFireFactor <= 1f)
                Gap("equipment.armourerUpgrade", "На возвращённом оружии не подтверждена доработка.");
        }
    }

    // ProvinceManager uses the nearest surviving US stronghold for both
    // factions, even when the supply depot belongs to the VC. Its timer can
    // lag the player by eight seconds after returning from the armourer.
    private static int ConstructionProvince(Vector3 site)
    {
        int province = -1;
        float distance = float.MaxValue;
        foreach (var b in BaseManagerUSA.Instance.AllBases)
        {
            if (!b || (b.RefStrongholdControl && b.RefStrongholdControl.Destroyed)) continue;
            float d = (b.transform.position - site).sqrMagnitude;
            if (d >= distance) continue;
            province = b.Province;
            distance = d;
        }
        return province;
    }

    private IEnumerable<float> SupplyOutpost(Vector3 origin, bool delivery)
    {
        var m = BuildManagerVietnam.Instance;
        var b = BuildVietnamUI.Instance;
        var menu = BuildUI.Instance;
        var main = GameMainUI.Instance;
        var panel = Vc ? menu.Build_VC_UI : menu.Build_USA_UI;
        var w = WeaponManager.Instance;
        var p = PlayerMotor.Instance;
        var bases = BaseCommandManager.Instance;
        if (!SupplyOffline() || !bases || !m || !b || !w || !p || p.Flying || p.Sailing ||
            p.DrivingTank || p.POWWeaponsTaken || p.Eating || PlayerStats.Instance.PlayerIsDead ||
            m.BuildVisualizer || panel.activeSelf || GameManager.Instance.Paused || bases.Bases.Count != 0)
        {
            if (!bases || bases.Bases.Count == 0) Gap("equipment.outpost", "Начать стройку на местности сейчас нельзя.");
            yield break;
        }
        int[] candidates = Vc ? new[]{107, 115, 123} : new[]{66, 68, 16};
        int min = candidates.Where(i => m.SupplyCost.Count > i && m.SupplyCost[i] > 0)
            .Select(i => m.SupplyCost[i]).DefaultIfEmpty(int.MaxValue).Min();
        int potential = m.SuppliesCarriedPlayer;
        foreach (var soldier in SquadManager.Instance.SoldiersInPlayerSquad)
            if (soldier && !soldier.Dead && !soldier.WIA && !soldier.MIA) potential += soldier.ConstructionMaterials;
        Note($"Командный пункт стоит от {min}, у игрока и бойцов {potential}.");
        if (min == int.MaxValue || (potential < min && !delivery))
        {
            Gap("equipment.outpost", "У отделения недостаточно стройматериалов.");
            yield break;
        }
        p.transform.position = origin;
        yield return .35f;
        if (main.FollowButton && main.FollowButton.isActiveAndEnabled && main.FollowButton.interactable)
            main.FollowButton.onClick.Invoke();
        yield return .4f;
        int province = ConstructionProvince(origin);
        if (delivery)
        {
            float start = Time.time, stop = Time.realtimeSinceStartup + 24f;
            while (ProvinceManager.Instance.ActiveProvince != province && Time.time - start < 10 &&
                Time.realtimeSinceStartup < stop && !PlayerStats.Instance.PlayerIsDead) yield return .25f;
            if (province < 0 || ProvinceManager.Instance.ActiveProvince != province)
            {
                Gap("equipment.delivery", $"Не подтверждена провинция склада {province}. " + DeliveryState());
                yield break;
            }
        }
        var site = Vector3.zero;
        var direction = Vector3.zero;
        var localBases = Vc ? BaseManagerVC.Instance.AllBases : BaseManagerUSA.Instance.AllBases;
        Vector3 drop = Vector3.zero;
        int best = int.MinValue;
        for (int i = 0; i < 24; i++)
        {
            Vector3 outward = Quaternion.Euler(0, i * 15, 0) * Vector3.forward;
            Vector3 sample = origin + outward * 305f + Vector3.up * 100f;
            if (!Physics.Raycast(sample, Vector3.down, out RaycastHit ground, 200f) ||
                !ground.transform.CompareTag("Terrain") || ground.point.y < 2 || ground.normal.y < .9f) continue;
            bool nearBase = false;
            foreach (var other in localBases)
                if (other && (other.transform.position - ground.point).sqrMagnitude <= 265f * 265f) { nearBase = true; break; }
            if (nearBase) continue;
            if (delivery)
            {
                if (!LevelSite(ground.point - outward * 16f, out var storage) ||
                    ConstructionProvince(storage) != province || ConstructionProvince(ground.point) != province) continue;
                int room = 0;
                for (int j = 0; j < 12; j++)
                    if (LevelSite(ground.point + Quaternion.Euler(0, j * 30, 0) * Vector3.forward * 43f, out _)) room++;
                int score = 2 * room - Mathf.RoundToInt(Mathf.Abs(ground.point.y - origin.y));
                if (score <= best) continue;
                best = score;
                drop = storage;
            }
            site = ground.point + Vector3.up * .5f;
            direction = outward;
            if (!delivery || best == 24) break;
        }
        if (direction.sqrMagnitude < .1f)
        {
            Gap("equipment.outpost", "Нет подходящей суши за пределами существующих баз.");
            yield break;
        }
        if (delivery)
        {
            var homeBase = Vc ? BaseManagerVC.Instance.FindBaseNearestPlayer() : BaseManagerUSA.Instance.FindBaseNearestPlayer();
            if (!homeBase || !SupplyHome(origin, homeBase.transform.position, out var home) ||
                ConstructionProvince(home) != province)
            {
                Gap("equipment.delivery", "Не найдено место пополнения запасов у начальной базы.");
                yield break;
            }
            int budget = min + DeliveryBuildings().Sum(choice => m.SupplyCost[choice]);
            Note($"Смета базы {budget}, точка разгрузки {drop}, провинция {province}, разница высот {Mathf.Abs(drop.y - home.y):F1} м.");
            foreach (float t in HaulConstructionSupplies(home, drop, budget, "equipment.delivery", 8)) yield return t;
            if (PlayerStats.Instance.PlayerIsDead || GameManager.Instance.Paused || !SupplyOffline()) yield break;
        }
        else if (m.SuppliesCarriedPlayer > 0 && LevelSite(site - direction * 16f, out var nearby))
        {
            // Far-away squad members do not count as nearby supplies. The H
            // action transfers their cargo too, without waiting for pathfinding.
            foreach (float t in HaulConstructionSupplies(origin, nearby, min, "equipment.outpost", 1)) yield return t;
            if (PlayerStats.Instance.PlayerIsDead || GameManager.Instance.Paused || !SupplyOffline()) yield break;
        }
        Note($"Подготовка, перенос персонажа на участок суши для стройки {origin} → {site}. Проверяем припасы поблизости.");
        p.transform.position = site;
        p.transform.rotation = Quaternion.LookRotation(direction);
        yield return 1f;
        float until = Time.realtimeSinceStartup + 18;
        m.SupplyDumpsNearUpdate();
        while (m.SuppliesNear < min && Time.realtimeSinceStartup < until && !PlayerStats.Instance.PlayerIsDead)
        {
            yield return .5f;
            m.SupplyDumpsNearUpdate();
        }
        var nearest = Vc ? BaseManagerVC.Instance.FindBaseNearestPlayer() : BaseManagerUSA.Instance.FindBaseNearestPlayer();
        Note($"На площадке доступно {m.SuppliesNear}, ближайшая база за {(nearest ? (nearest.transform.position-p.transform.position).magnitude : -1):F1} м.");
        if (!nearest || !BaseManagerUSA.Instance.FindBaseNearestPlayer() || m.SuppliesNear < min ||
            p.Swimming || p.Flying || p.DrivingTank || p.POWWeaponsTaken || p.Eating || w.HealingBandage.activeSelf ||
            PlayerStats.Instance.PlayerIsDead || (nearest.transform.position - p.transform.position).sqrMagnitude <= 62500f)
        {
            Gap("equipment.outpost", "На площадке не выполнены требования игры по дистанции или снабжению.");
            yield break;
        }
        bool rootWasOpen = main.BuildUI.activeSelf;
        w.AllWeaponsUnEquip();
        w.ShovelEquip();
        yield return .12f;
        try
        {
            if (!w.ShovelInHands || !(Vc ? WeaponsUI.Instance.ShovelUI_VC : WeaponsUI.Instance.ShovelUI_USA).activeInHierarchy)
            {
                Gap("equipment.outpost", "Лопата недоступна на площадке.");
                yield break;
            }
            main.BuildUI.SetActive(true);
            panel.SetActive(true);
            b.StartCoroutine("MainTimer");
            b.UpdateSuppliesUI();
            yield return .12f;
            var buttons = SupplyButtons(panel);
            if (buttons.TryGetValue("ChangeBuildMenuPage", out var next))
            {
                next.onClick.Invoke();
                yield return .12f;
                buttons = SupplyButtons(panel);
            }
            int choice = candidates.Where(i => buttons.ContainsKey("BuildButton" + i) && m.SupplyCost.Count > i &&
                m.SupplyCost[i] > 0 && m.SupplyCost[i] <= m.SuppliesNear).OrderBy(i => m.SupplyCost[i]).FirstOrDefault();
            if (choice == 0)
            {
                Gap("equipment.outpost", "На открытой странице нет доступного командного пункта.");
                yield break;
            }
            b.BuildInfo(choice);
            yield return .1f;
            WorldPanel("equipment.outpostCost", panel);
            int price = m.SupplyCost[choice], start = m.SuppliesNear, buildings = m.BuiltObjects.Count;
            buttons["BuildButton" + choice].onClick.Invoke();
            yield return .15f;
            if (!m.BuildVisualizer || m.ActiveBuildId != choice || !w.ShovelInHands || !SupplyOffline())
            {
                Gap("equipment.outpost", "Макет командного пункта не подтверждён.");
                yield break;
            }
            int balance = ConstructionBalance(m);
            m.Build(choice);
            int spent = balance - ConstructionBalance(m);
            if (spent != price) Gap("equipment.outpostPrice", "Изменение запаса не совпало со стоимостью командного пункта.");
            yield return 1.1f;
            m.SupplyDumpsNearUpdate();
            Inspect("equipment.outpostBuilt");
            Note($"Командный пункт {choice}, цена {price}, списано {spent}, припасы рядом {start} → {m.SuppliesNear}, объектов {buildings} → {m.BuiltObjects.Count}, баз {bases.Bases.Count}.");
            if (m.BuiltObjects.Count != buildings + 1 || bases.Bases.Count == 0)
                Gap("equipment.outpost", "Подтверждения строительства новой базы нет.");
        }
        finally
        {
            if (panel.activeSelf) b.BuildBackButton();
            main.BuildUI.SetActive(rootWasOpen);
            if (w.ShovelInHands) w.ShovelUnEquip();
        }
        if (bases.Bases.Count == 1 && !panel.activeSelf && !PlayerStats.Instance.PlayerIsDead)
            foreach (float t in CheckBuildMessages(main.BuildUI, panel, b, "equipment.build.xp.base")) yield return t;
    }

    private static bool CommandInReach(Device device)
    {
        var ui = DeviceUI.Instance;
        return device && ui && ui.DeviceMainUI.activeInHierarchy && ui.ActiveDevice == device &&
            (PlayerMotor.Instance.HeadTransform.position - device.transform.position).magnitude < 3;
    }

    private static IEnumerable<float> AimCommand(Device device)
    {
        var p = PlayerMotor.Instance;
        var head = p.HeadTransform;
        var collider = device.GetComponent<Collider>();
        if (!collider || !collider.enabled || !device.CompareTag("Device")) yield break;
        var center = SupplyInteractionCenter(collider);
        // The narrow crew and vehicle buttons share an edge. Approach from
        // the front if the original viewing angle would select a neighbour.
        var face = device.transform.forward;
        var board = device.GetComponentInParent<BaseCommandPanel>();
        if (board && board.VehicleName) face = board.VehicleName.transform.forward;
        foreach (var direction in new[] {head.forward, face, -face, device.transform.right, -device.transform.right})
        {
            if (Mathf.Abs(direction.y) > .5f) continue;
            foreach (float distance in new[]{1.35f, .9f, .65f})
            {
                var eye = center - direction * distance;
                if (!Physics.Raycast(eye + direction * .3f, direction, out RaycastHit probe, 3f) ||
                    probe.transform != device.transform) continue;
                var turn = head.localRotation;
                try
                {
                    p.transform.position += eye - head.position;
                    head.rotation = Quaternion.LookRotation(direction);
                    p.RayCastForward();
                    if (CommandInReach(device)) yield break;
                }
                finally { head.localRotation = turn; }
                yield return .05f;
            }
        }
    }

    private IEnumerable<float> SupplyCommand(Vector3 origin)
    {
        var ui = DeviceUI.Instance;
        var command = BaseCommandManager.Instance;
        bool Ready() => command && command.Bases.Count == 1 && command.Bases[0] &&
            SupplyOffline() && !PlayerStats.Instance.PlayerIsDead && !GameManager.Instance.Paused;
        if (Ready())
        {
            var center = command.Bases[0].transform.position;
            var panel = SupplyObjects<BaseCommandPanel>().FirstOrDefault(b => (b.transform.position - center).sqrMagnitude < 30f * 30f);
            if (panel)
            {
                yield return 2f;
                if (Ready() && panel)
                    foreach (float t in ReadCommandBoard(panel!, Ready)) yield return t;
            }
        }
        var devices = SupplyObjects<Device>().Where(d => d.refBaseCommandPanelVehicleSpawn ||
            d.refBaseCommandPanelVehicleChange || d.refBaseCommandPanelReinforcements)
            .OrderBy(d => (d.transform.position - origin).sqrMagnitude).ToArray();
        Note($"Действующих элементов командного пункта {devices.Length}, баз игрока {BaseCommandManager.Instance?.Bases.Count}");
        int used = 0;
        foreach (var device in devices.Take(8))
        {
            if (!device || !ui || (device.transform.position - origin).magnitude > 350) continue;
            Note("Подготовка, подвод к существующей кнопке командного пункта " + device.name);
            foreach (float step in AimCommand(device)) yield return step;
            if (!CommandInReach(device)) continue;
            WorldPanel("equipment.commandAction" + used, ui.DeviceMainUI);
            ui.TurnDeviceOnOff();
            Inspect("equipment.commandResult" + used++);
            yield return .15f;
        }
        if (used == 0) Gap("equipment.commandAction", "Нет доступной панели заявок своей базы в пределах взаимодействия.");
    }
}
