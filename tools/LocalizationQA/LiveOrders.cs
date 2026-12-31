using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class QaStep
{
    // PlayerUI.CommandSubMenus handles F1–F3 inline. Mirror its panel transitions
    // only from the visible command bar. Each action goes to the game's controller.
    [HideFromIl2Cpp]
    private IEnumerable<float> LiveSubmenu(int number, string id, Action issue)
    {
        var s = SquadUI.Instance;
        var m = GameMainUI.Instance;
        var top = new[] { s.SubMenuF1Button, s.SubMenuF2Button, s.SubMenuF3Button,
            m.ChargeButton.gameObject, m.FollowButton.gameObject };
        var menus = new[] { s.SubMenuF1, s.SubMenuF2, s.SubMenuF3 };
        if (GameManager.Instance.Paused || PlayerMotor.Instance.DoorGunner ||
            menus.Any(p => !p || p.activeSelf) || !top[number - 1].activeInHierarchy)
        {
            Gap(id, $"Недоступно меню F{number}.");
            yield break;
        }
        bool[] active = top.Select(p => p.activeSelf).ToArray();
        var page = menus[number - 1];
        try
        {
            page.SetActive(true);
            foreach (var p in top) p.SetActive(false);
            yield return .12f;
            WorldPanel(id + ".menu", page, true);
            if (page.activeInHierarchy && !GameManager.Instance.Paused) issue();
        }
        finally
        {
            page.SetActive(false);
            for (int i = 0; i < top.Length; i++) top[i].SetActive(active[i]);
        }
    }

    [HideFromIl2Cpp]
    private static int OrdersCount(Func<SoldierMotor, bool> test)
    {
        int n = 0;
        foreach (var soldier in SquadManager.Instance.SoldiersInPlayerSquad)
            if (soldier && !soldier.Dead && soldier.isActiveAndEnabled && test(soldier)) n++;
        return n;
    }

    [HideFromIl2Cpp]
    private void OrdersResult(string id, Func<SoldierMotor, bool> test)
    {
        int n = OrdersCount(test);
        Note($"{id} — приказ принят, бойцов с ожидаемым состоянием: {n} из {OrdersCount(_ => true)}.");
        if (n == 0) Gap(id, "У бойцов нет ожидаемой реакции на приказ.");
        Inspect(id);
    }

    [HideFromIl2Cpp]
    private static IEnumerable<string> ActiveReplies()
    {
        var q = QuickTextUI.Instance;
        foreach (var label in new[] { q.QuickTextDisplay, q.QuickTextLine2Display, q.QuickTextLine3Display,
            q.QuickTextLine4Display, q.QuickTextLine5Display, q.QuickTextColorDisplay })
            if (label && label.isActiveAndEnabled) yield return label.text;
    }

    private bool OrdersMessage(string id, params string[] expected)
    {
        foreach (var reply in ActiveReplies())
            if (expected.Contains(reply))
            {
                Note(id + " — " + reply);
                return true;
            }
        Gap(id, "Не найдена активная строка ответа «" + string.Join("» / «", expected) + "».");
        return false;
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> CheckLiveOrders()
    {
        var s = SquadManager.Instance;
        var ui = SquadUI.Instance;
        var m = GameMainUI.Instance;
        var soldiers = SoldierManager.Instance;
        var player = PlayerMotor.Instance;
        if (!player || !s || !ui || !m || !soldiers || !QuickTextUI.Instance ||
            player.DoorGunner || player.Flying || player.DrivingTank || GameManager.Instance.Paused || m.Map.activeSelf)
        {
            Gap("combat.live", "Для приказов требуется действующий пехотинец с закрытой картой.");
            yield break;
        }
        Note("Приказы через контроллеры игры. Клавиши в ОС не нажимаются. Доступ к рации определяет игра.");
        for (int n = 0; n < 16 && (!s.PlayerSquad || OrdersCount(_ => true) == 0); n++) yield return .25f;
        bool ready = s.PlayerSquad && OrdersCount(_ => true) > 0;
        foreach (var unit in s.SoldiersInPlayerSquad)
            if (!unit || !unit.FromSoldierAI) ready = false;
        if (ready)
        {
            Inspect("combat.live.commands");
            foreach (float t in LiveSubmenu(1, "combat.live.wedge", () => {
                s.SquadWedgeFormation();
                s.RallySquad();
            })) yield return t;
            OrdersResult("combat.live.wedge", x => x.WedgeFormation && x.FollowTarget == player.RefSoldierMotor);
            OrdersMessage("combat.live.wedge", "Построение клином");
            yield return .3f;
            for (int i = 0; i < 2; i++)
            {
                bool target = !s.SquadHoldingFire;
                string id = target ? "combat.live.hold" : "combat.live.fire";
                foreach (float t in LiveSubmenu(2, id, s.SquadHoldFire)) yield return t;
                OrdersResult(id, x => x.HoldFire == target);
                OrdersMessage(id, target ? "Отделение: огонь не открывать" : "Отделение: огонь по готовности");
                yield return .2f;
            }
            for (int i = 0; i < 2; i++)
            {
                bool crouch = !soldiers.SquadCrouching;
                string id = crouch ? "combat.live.crouch" : "combat.live.stand";
                foreach (float t in LiveSubmenu(3, id, soldiers.SoldiersCrouchCommand)) yield return t;
                OrdersResult(id, x => (x.Crouch || x.CrouchNoAim) == crouch);
                yield return .3f;
            }
            foreach (float t in LiveSubmenu(2, "combat.live.radioman", s.RadioManCall)) yield return t;
            Inspect("combat.live.radioman");
            var op = s.PlayerSquad.SquadRadio;
            if (op && !op.Dead)
            {
                Note($"Радист отделения на расстоянии {(op.transform.position - player.transform.position).magnitude:0.0} м.");
                for (int i = 0; i < 16 && !LiveRadioReady(); i++) yield return .25f;
            }
        }
        else Gap("combat.live.commands", "В отделении нет готовых к выполнению приказа бойцов.");
        if (!ready || !s.PlayerSquad || OrdersCount(_ => true) == 0)
        {
            Gap("combat.live.charge", "Нет готовых бойцов для приказов F4 и F5.");
            yield break;
        }
        // F4 is last, followed immediately by the normal F5 recall.
        if (!m.ChargeButton.gameObject.activeInHierarchy || !m.FollowButton.gameObject.activeInHierarchy)
        {
            Gap("combat.live.charge", "Панели F4 или F5 скрыты.");
            yield break;
        }
        if (s.SquadHoldingPosition) s.SquadHoldPosition();
        m.SoldiersNearFollowButtonClick();
        m.SoldiersChargeForward();
        OrdersResult("combat.live.charge", x => x.Opmode == 3);
        OrdersMessage("combat.live.charge", "Точка маршрута задана", "В атаку до метки", "В атаку на 100 м вперёд");
        yield return .35f;
        if (!s.SquadHoldingRanks) s.SquadHoldPosition();
        m.SoldiersNearFollowButtonClick();
        OrdersResult("combat.live.follow", x => x.Opmode == 1 && x.FollowTarget == player.RefSoldierMotor);
        yield return .25f;
        if (!ui.SquadMembersUI.activeSelf && GameManager.Instance.ArmyBranchUS != 5)
        {
            bool button = ui.SquadButton.activeSelf, dog = ui.DogUI && ui.DogUI.activeSelf;
            try
            {
                ui.SquadUpdateUI();
                ui.SquadMembersUI.SetActive(true);
                ui.SquadButton.SetActive(false);
                if (ui.DogUI) ui.DogUI.SetActive(false);
                yield return .15f;
                WorldPanel("combat.live.roster", ui.SquadMembersUI);
            }
            finally
            {
                ui.SquadMembersUI.SetActive(false);
                ui.SquadButton.SetActive(button);
                if (ui.DogUI) ui.DogUI.SetActive(dog);
            }
        }
    }

    private bool LiveRadioReady()
    {
        var r = RadioUI.Instance;
        var manager = RadioManager.Instance;
        if (!r || !manager || !manager.ActiveSquadRadio || !manager.ActiveSquadRadio.isActiveAndEnabled) return false;
        var station = manager.ActiveSquadRadio;
        var button = Vc ? r.NearRadioButton_VC : r.NearRadioButton_US;
        return button && button.gameObject.activeSelf && button.interactable && (station.Faction == 2) == Vc &&
            (station.transform.position - PlayerMotor.Instance.transform.position).sqrMagnitude < 20.25f;
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> LiveSupport()
    {
        var r = RadioUI.Instance;
        var manager = RadioManager.Instance;
        var player = PlayerMotor.Instance.transform;
        if (!r || !manager || manager.UsingRadio || !WeaponManager.Instance ||
            (!Vc && WeaponManager.Instance.SecondaryWeapon == 11))
        {
            Gap("combat.live.support", "Рация занята или требуется отдельный режим переносной станции.");
            yield break;
        }
        var start = player.position;
        int province = ProvinceManager.Instance.ActiveProvince;
        bool moved = false;
        try
        {
            if (!LiveRadioReady())
            {
                RadioPCR25? closest = null;
                float dist = 2250000f;
                foreach (var obj in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<RadioPCR25>(), false))
                {
                    var item = obj.TryCast<RadioPCR25>();
                    if (!item || !item!.isActiveAndEnabled || (item.Faction == 2) != Vc ||
                        (item.RefSoldierMotor && item.RefSoldierMotor.Dead)) continue;
                    float d = (item.transform.position - start).sqrMagnitude;
                    if (d < dist) { closest = item; dist = d; }
                }
                if (closest)
                {
                    var unit = closest!.RefSoldierMotor;
                    var target = unit ? unit.transform.position : closest.transform.position;
                    Note($"Подход к доступной рации в провинции {province}: {start} → {target}.");
                    moved = true;
                    player.position = target + new Vector3(1f, .4f, 0f);
                    for (int i = 0; i < 16 && !LiveRadioReady(); i++) yield return .25f;
                }
            }
            Require(ProvinceManager.Instance.ActiveProvince == province, "При подходе к рации изменилась провинция.");
            if (!LiveRadioReady())
            {
                Gap("combat.live.support", Vc ? "Нет действующей рации отделения ВК. Стационарная рация проверяется отдельно." : "Игра не предоставила доступ к рации США.");
                yield break;
            }
            Inspect("combat.live.nearRadio");
            var station = manager.ActiveSquadRadio;
            var panel = Vc ? r.OperateSquadRadioNVAVC_UI : r.OperateRadioUI;
            if (panel.activeSelf || !station.RefRadioChord || !station.WiresFixed || !station.HeadSetFixed ||
                !PlayerTools.Instance || !PlayerTools.Instance.RadioHandset)
            {
                Gap("combat.live.support", "Не удалось взять трубку рации.");
                yield break;
            }
            // Same X transitions as PlayerUI.Radio / RadioSquadNVA, after the game's own proximity check.
            AirplaneAI? delivery = null;
            try
            {
                manager.UsingRadio = true;
                panel.SetActive(true);
                station.RefRadioChord.gameObject.SetActive(true);
                station.WiresFixed.SetActive(false);
                station.HeadSetFixed.SetActive(false);
                PlayerTools.Instance.RadioHandset.SetActive(true);
                yield return .2f;
                if (!panel.activeInHierarchy || !LiveRadioReady() || manager.ActiveSquadRadio != station)
                {
                    Gap("combat.live.support", "При открытии рации потерян контакт с радистом.");
                    yield break;
                }
                WorldPanel("combat.live.receiver", panel);
                if (Vc)
                {
                    var strategy = StrategyManagerVC.Instance;
                    var guns = FirebaseArtilleryManagerVC.Instance;
                    if (!strategy || !UnitPrefabsVC.Instance)
                    {
                        Gap("combat.live.resupply", "Нет управления снабжением ВК в этой сцене.");
                        yield break;
                    }
                    // B does not depend on the porters or the supply trail used by F.
                    if (guns && UnitPrefabsVC.Instance.ArtilleryShell122mm && !GameManager.Instance.Paused &&
                        !PlayerStats.Instance.PlayerIsDead && strategy.RadioReqCooldown_Artillery <= 0)
                    {
                        var previous = guns.projectile;
                        strategy.RadioRequestArtillerySquad();
                        Inspect("combat.live.artillery");
                        Note($"Артиллерия ВК, B. Таймер {strategy.RadioReqCooldown_Artillery}, снарядов {guns.shellAmount}.");
                        OrdersMessage("combat.live.artillery", "Артиллерия: принято", "Артиллерия не достаёт до цели");
                        float until = Time.realtimeSinceStartup + 12;
                        while (Time.realtimeSinceStartup < until && (!guns.projectile || guns.projectile == previous))
                            yield return .15f;
                        if (guns.projectile && guns.projectile != previous && !guns.rocketStrike)
                        {
                            Note("После запроса ВК появился снаряд " + guns.projectile.name);
                            Inspect("combat.live.fire");
                        }
                        else Gap("combat.live.fire", "После ответа артиллерии ВК не замечено нового снаряда.");
                    }
                    else Gap("combat.live.artillery", "Нет доступной артиллерии ВК или идёт перезарядка.");
                    if (!LiveRadioReady() || manager.ActiveSquadRadio != station || !panel.activeInHierarchy ||
                        GameManager.Instance.Paused || PlayerStats.Instance.PlayerIsDead)
                    {
                        Gap("combat.live.resupply", "Перед запросом F потерян доступ к рации.");
                        yield break;
                    }
                    // The marker is unassigned in both Vietnam scenes of Update 63.
                    if (!strategy.SupplyTrailWaypointPrefab || !UnitPrefabsVC.Instance.SoldierPorterNVAT1)
                    {
                        Gap("combat.live.resupply", $"В сцене нет объекта для запроса F. Маркер пути {strategy.SupplyTrailWaypointPrefab != null}, носильщик {UnitPrefabsVC.Instance.SoldierPorterNVAT1 != null}.");
                        yield break;
                    }
                    int before = strategy.SupplyTrailPorters.Count;
                    strategy.RadioRequestResupplySquad();
                    Inspect("combat.live.resupply");
                    int created = strategy.SupplyTrailPorters.Count - before;
                    Note($"Запрос снабжения ВК, добавлено носильщиков: {created}.");
                    OrdersMessage("combat.live.resupply", created > 0 ? "Вас понял" : "Отрицательно");
                    if (created != 4) Gap("combat.live.resupply", "Группа снабжения ВК не вышла в полном составе.");
                }
                else
                {
                    if (manager.ActiveRadioChannel < 0 || manager.ActiveRadioChannel > 8 || r.ChannelUI.Count < 9 ||
                        manager.ChannelNames.Count < 9 || manager.ChannelTransmitable.Count < 9)
                    {
                        Gap("combat.live.channels", "Нет доступа к сетке частот США.");
                        yield break;
                    }
                    // Visit the full dial before making requests.
                    int startChannel = manager.ActiveRadioChannel;
                    for (int i = 0; i < startChannel; i++) r.FrequencyDownButtonClick();
                    for (int i = 0; i <= 8; i++)
                    {
                        if (i > 0) r.FrequencyUpButtonClick();
                        Require(manager.ActiveRadioChannel == i, "Не выбран канал " + i);
                        WorldPanel("combat.live.tune" + i, panel);
                    }
                    var air = AirForceManagerUSA.Instance;
                    var units = UnitPrefabsUSA.Instance;
                    for (int i = 0; i < 5; i++) r.FrequencyDownButtonClick();
                    if (air && units && units.O1A_BirdDogT1 && manager.ActiveRadioChannel == 3 &&
                        LiveRadioReady() && manager.ActiveSquadRadio == station && panel.activeInHierarchy &&
                        air.O1ABirdDogFACCooldownTime <= 0 && !GameManager.Instance.Paused && !PlayerStats.Instance.PlayerIsDead)
                    {
                        air.RequestForwardAirControlO1ABirdDog();
                        Inspect("combat.live.fac");
                        OrdersMessage("combat.live.fac", "Авианаводчик: принято");
                        Note($"Запрос воздушной разведки F, таймер {air.O1ABirdDogFACCooldownTime} с.");
                        if (r.IncomingRadioMsgText.isActiveAndEnabled && r.IncomingRadioMsgText.text.StartsWith("«Бёрд-Дог»"))
                            Note("Донесение: " + r.IncomingRadioMsgText.text);
                        else Gap("combat.live.fac", "Не видно входящего донесения авианаводчика.");
                        if (air.O1ABirdDogFACCooldownTime > 0)
                        {
                            air.RequestForwardAirControlO1ABirdDog();
                            Inspect("combat.live.facRetry");
                            OrdersMessage("combat.live.facRetry", "Авианаводчик: отказано");
                        }
                        else Gap("combat.live.facRetry", "У вызова разведки не запустился таймер.");
                    }
                    else Gap("combat.live.fac", "Воздушная разведка недоступна на частоте 46 МГц.");
                    r.FrequencyUpButtonClick();
                    if (air && manager.ActiveRadioChannel == 4 && LiveRadioReady() &&
                        manager.ActiveSquadRadio == station && panel.activeInHierarchy)
                        CheckFireSupport(air);
                    r.FrequencyUpButtonClick();
                    // Allow the fire mission and FAC acknowledgements to leave the five-line queue.
                    yield return 2.8f;
                    if (!air || manager.ActiveRadioChannel != 5 || air.AmmoResupplyCooldownTime > 0 || !LiveRadioReady() ||
                        manager.ActiveSquadRadio != station || !panel.activeInHierarchy || GameManager.Instance.Paused ||
                        PlayerStats.Instance.PlayerIsDead || !units || !units.UH1H_HueyT1 || !units.AmmoCrateMainAirdropped ||
                        !units.AmmoCrateSecondaryAirdropped || !units.M18SmokeGrenadeYellow)
                    {
                        Gap("combat.live.resupply", "Занят канал снабжения или действует перезарядка.");
                        yield break;
                    }
                    // Squad radio uses no PRR-9 battery. Skip the separate Steam usage counter.
                    air.RequestAmmoResupply();
                    if (air.Helicopter1) delivery = air.Helicopter1.GetComponent<AirplaneAI>();
                    Inspect("combat.live.resupply");
                    OrdersMessage("combat.live.resupply", "Боеприпасы в пути…");
                    Note($"Запрос боеприпасов США, задержка следующего вызова: {air.AmmoResupplyCooldownTime} с.");
                    if (air.AmmoResupplyCooldownTime <= 0) Gap("combat.live.resupply", "Не подтверждено принятие запроса США.");
                    // The aircraft share a spawn point. Give the first helicopter time to depart.
                    yield return 6f;
                    // K, J and G are separate requests on the same accessible channel.
                    // Keep the receiver open. Never reset a cooldown or inject an answer.
                    bool CanCall() => units && LiveRadioReady() && manager.ActiveSquadRadio == station &&
                        manager.ActiveRadioChannel == 5 && panel.activeInHierarchy &&
                        !GameManager.Instance.Paused && !PlayerStats.Instance.PlayerIsDead;
                    if (CanCall() && units.UH1H_HueyMedevacT1 && air.MedevacCooldownTime <= 0)
                    {
                        air.RequestMedevac(player.position);
                        Inspect("combat.live.medevac");
                        OrdersMessage("combat.live.medevac", "Санитарный вертолёт в пути…");
                        Note($"Медэвакуация K, задержка следующего вызова {air.MedevacCooldownTime} с.");
                        if (air.MedevacCooldownTime <= 0) Gap("combat.live.medevac", "Вызов санитарного вертолёта не подтверждён.");
                    }
                    else Gap("combat.live.medevac", "Вызов санитарного вертолёта сейчас недоступен.");
                    yield return .12f;
                    if (CanCall() && air.CobraCooldownTime <= 0 && !air.CobraFound &&
                        (GameManager.Instance.StartYear + TimeManager.Instance.GameYears <= 1965 ?
                            units.UH1H_GunshipT1 : units.AH1G_CobraT1) &&
                        !air.CobrasDeployed.ToArray().Any(a => !a || !a.RefAirplaneAI))
                    {
                        air.RequestAirSupport();
                        Inspect("combat.live.airSupport");
                        Note($"Авиационная поддержка J, переадресация {air.CobraFound}, задержка следующего вызова {air.CobraCooldownTime} с.");
                        if (!air.CobraFound) OrdersMessage("combat.live.airSupport", "«Кобра» в пути…");
                        if (air.CobraFound || air.CobraCooldownTime <= 0)
                            Gap("combat.live.airSupport", "Новый вызов с сообщением о вылете не подтверждён. Проверить наличие вертолёта поблизости.");
                    }
                    else Gap("combat.live.airSupport", "Нет готового к вызову звена авиационной поддержки.");
                    yield return .12f;
                    bool transport = units && (GameManager.Instance.StartYear >= 1965 ?
                        units.UH1H_Huey_M134T1 && units.UH1H_HueyT1 : units.CH34D_SeahorseT1 && units.UH1H_HueyT1);
                    if (CanCall() && transport && AirCavalryManager.Instance && StrategyManagerUSA.Instance &&
                        !WeaponManager.Instance.justPickedUpRadio && air.HueyCooldownTime <= 0)
                    {
                        AirCavalryManager.Instance.RequestReinforcements();
                        Inspect("combat.live.reinforcements");
                        OrdersMessage("combat.live.reinforcements", "Подкрепление в пути");
                        Note($"Подкрепление G, задержка следующего вызова {air.HueyCooldownTime} с.");
                        if (air.HueyCooldownTime <= 0) Gap("combat.live.reinforcements", "Вылет подкреплений не подтверждён.");
                    }
                    else Gap("combat.live.reinforcements", "Переброска подкреплений сейчас недоступна.");
                }
                yield return .3f;
                Inspect("combat.live.reply");
            }
            finally
            {
                manager.UsingRadio = false;
                panel.SetActive(false);
                if (station)
                {
                    station.RefRadioChord.gameObject.SetActive(false);
                    station.WiresFixed.SetActive(true);
                    station.HeadSetFixed.SetActive(true);
                }
                PlayerTools.Instance.RadioHandset.SetActive(false);
            }
            if (!Vc) foreach (float t in ObserveDelivery(delivery)) yield return t;
        }
        finally
        {
            if (moved && player) { player.position = start; Note("Возврат от рации в " + start); }
        }
    }

    private void CheckFireSupport(AirForceManagerUSA air)
    {
        const string id = "combat.live.artillery";
        var guns = FirebaseArtilleryManager.Instance;
        var bases = BaseManagerUSA.Instance;
        int region = GameManager.Instance.Region;
        if (!guns || !bases || !air.StrikePosMarker || guns.UseMapCoords || guns.FireSupportCooldownTime > 0 ||
            GameManager.Instance.Paused || PlayerStats.Instance.PlayerIsDead)
        {
            Gap(id, "Запрос M102 сейчас недоступен.");
            return;
        }
        var stations = region switch
        {
            1 => bases.MekongFireBases, 2 => bases.SaigonFireBases,
            3 => bases.HighlandsFireBases, 4 => bases.DMZFireBases, _ => null
        };
        if (stations == null || stations.Count == 0 || stations.ToArray().Any(b => !b || !b.RefStrongholdControl))
        {
            Gap(id, "Нет готовых баз огневой поддержки в регионе " + region);
            return;
        }
        // Look for visible terrain rather than reusing a stale marker or setting target coordinates.
        var head = PlayerMotor.Instance.Head.transform;
        var rotation = head.rotation;
        try
        {
            foreach (float pitch in new[] { .5f, 1f, 2f, 5f, -2f })
            for (int i = 0; i < 36; i++)
            {
                var direction = Quaternion.Euler(pitch, 10 * i, 0) * Vector3.forward;
                if (!Physics.Raycast(head.position + direction, direction, out RaycastHit hit, 500f) ||
                    hit.distance < 150 || !hit.transform.CompareTag("Terrain") || hit.point.y < 1) continue;
                head.rotation = Quaternion.LookRotation(direction);
                guns.BeehiveFlachettesUseStop();
                GameMainUI.Instance.MarkTarget();
                Inspect(id);
                var name = guns.FirebaseNearest?.RefStrongholdControl?.StrongholdName;
                var reply = ActiveReplies().FirstOrDefault(s => !s.StartsWith("Авианаводчик:") &&
                    (s.EndsWith(": принято") || s.EndsWith(": цель вне дальности огня")));
                Note($"Запрос M102, регион {region}, цель {air.RayStrikePos}, база {name}, ответ «{reply}».");
                if (!air.StrikePosSetByRay || string.IsNullOrEmpty(reply) || reply.StartsWith("FSB ") ||
                    reply.Contains("Firebase") || reply.Contains("UnityEngine."))
                    Gap(id, "Проверить отметку цели и название базы в ответе на запрос огня M102.");
                return;
            }
            Gap(id, "В поле зрения нет цели для M102 на расстоянии от 150 м.");
        }
        finally { head.rotation = rotation; }
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> ObserveDelivery(AirplaneAI? delivery)
    {
        const string id = "combat.live.ammoDrop";
        if (!delivery || !delivery!.AmmoResupplying)
        {
            Gap(id, "Не найден вертолёт с боеприпасами после запроса F.");
            yield break;
        }
        float stop = Time.realtimeSinceStartup + 90;
        float next = 0;
        while (Time.realtimeSinceStartup < stop && delivery && delivery.AmmoResupplying &&
            !PlayerStats.Instance.PlayerIsDead && !GameManager.Instance.Paused)
        {
            if (Time.realtimeSinceStartup >= next)
            {
                Note($"Вертолёт снабжения {delivery.name}, до игрока {(delivery.transform.position - PlayerMotor.Instance.transform.position).magnitude:0.0} м.");
                next = Time.realtimeSinceStartup + 15;
            }
            yield return .25f;
        }
        if (delivery && !delivery.AmmoResupplying && delivery.AmmoCrate)
        {
            Note($"Сброс боеприпасов: {delivery.name}, {delivery.AmmoCrate.name}, расстояние до игрока " +
                $"{(delivery.AmmoCrate.transform.position - PlayerMotor.Instance.transform.position).magnitude:0.0} м.");
            Inspect(id);
        }
        else Gap(id, "Не удалось подтвердить сброс ящика с вызванного вертолёта.");
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> LiveBaseRadio(Vector3 start)
    {
        var r = RadioUI.Instance;
        var player = PlayerMotor.Instance.transform;
        var saved = player.position;
        int province = ProvinceManager.Instance.ActiveProvince;
        RadioControl? nearest = null;
        float distance = 2250000f;
        foreach (var obj in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<RadioControl>(), false))
        {
            var radio = obj.TryCast<RadioControl>();
            if (!radio || !radio!.isActiveAndEnabled) continue;
            float d = (radio.transform.position - start).sqrMagnitude;
            if (d < distance) { distance = d; nearest = radio; }
        }
        if (!nearest) { Gap("combat.live.support", "Не найдено доступной рации ВК или ВНА."); yield break; }
        try
        {
            var target = nearest!.transform.position;
            Note($"Подход к стационарной рации ВК, провинция {province}: {saved} → {target}.");
            player.position = target + new Vector3(.65f, .1f, 0);
            for (int i = 0; i < 16 && !r.OperateRadioVC_UI.activeInHierarchy; i++) yield return .25f;
            Require(ProvinceManager.Instance.ActiveProvince == province, "При подходе к рации ВК изменилась провинция.");
            if (!r.OperateRadioVC_UI.activeInHierarchy || (player.position - target).sqrMagnitude >= 4f)
            {
                Gap("combat.live.support", "Игра не открыла рацию базы ВК при приближении.");
                yield break;
            }
            WorldPanel("combat.live.vcBase", r.OperateRadioVC_UI);
            StrategyManagerVC.Instance.RadioRequestTruck();
            Inspect("combat.live.truck");
            OrdersMessage("combat.live.truck", "Вас понял", "Отрицательно");
            if (QuickTextUI.Instance.QuickTextColorDisplay.text == "Отрицательно")
                Gap("combat.live.truck", "Игра отклонила запрос грузовика ВК.");
            else
            {
                StrategyManagerVC.Instance.RadioRequestTruck();
                Inspect("combat.live.truckRetry");
                OrdersMessage("combat.live.truckRetry", "Отрицательно");
            }
        }
        finally
        {
            if (player) { player.position = saved; Note("Возврат от рации базы ВК в " + saved); }
        }
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> CheckMapOrders()
    {
        var m = GameMainUI.Instance;
        var legend = MapLegendUI.Instance;
        var manager = SquadManager.Instance;
        if (!m || !legend || !manager || m.MapUI.activeSelf || manager.MapSquadSelected ||
            RadioManager.Instance.SelectAirstrikeTarget || RadioManager.Instance.SelectBarrageTarget ||
            PlayerMotor.Instance.Flying || GameManager.Instance.Paused)
        {
            Gap("combat.map", "Карта занята или недоступна.");
            yield break;
        }
        // The game silently discards a sixth simultaneous message. Let prior combat replies expire.
        yield return 2.7f;
        m.MapButtonClick();
        try
        {
            yield return .65f;
            var panel = Vc ? legend.ActiveSquadButtonsVC : legend.ActiveSquadButtonsUSA;
            var icon = SupplyObjects<StrongholdIconUI>().FirstOrDefault(i =>
                !i.Stronghold && i.Squad && i.Squad.faction == GameManager.Instance.Faction &&
                i.Squad.HomeBarracks && (Vc || i.Squad.HomeBarracks.RefBaseControl == CareerManager.Instance.PlayerMainBase ||
                RankManager.Instance.PlayerRank >= 4) && i.GetComponent<Collider>() && i.GetComponent<Collider>().enabled);
            if (!icon || !m.MapUI.activeInHierarchy)
            {
                Gap("combat.map", "На карте нет доступного значка подчинённого отделения.");
                yield break;
            }
            icon!.OnMouseDown();
            yield return .1f;
            Inspect("combat.map.select");
            if (manager.MapSquadSelected != icon.Squad)
            {
                Gap("combat.map", "Игра не выбрала отделение.");
                yield break;
            }
            if (!panel.activeInHierarchy) icon.OnMouseDown();
            yield return .1f;
            WorldPanel("combat.map.orders", panel);
            foreach (var (method,reply) in new[] {
                ("SquadFollow","Отделение движется к вам"),
                ("SquadFortify", Vc ? "Отделение готовит засаду" : "Отделение укрепляет позицию"),
                ("DeSelectSquad","Выбор отделения снят") })
            {
                if (!SupplyButtons(panel).TryGetValue(method, out var button) || manager.MapSquadSelected != icon.Squad)
                {
                    Gap("combat.map." + method, "У выбранного отделения нет активной кнопки.");
                    continue;
                }
                float until = Time.realtimeSinceStartup + 4f;
                var q = QuickTextUI.Instance;
                while (q.QuickTextDisplayUI.activeSelf && q.QuickTextLine2DisplayUI.activeSelf &&
                       q.QuickTextLine3DisplayUI.activeSelf && q.QuickTextLine4DisplayUI.activeSelf &&
                       q.QuickTextLine5DisplayUI.activeSelf && Time.realtimeSinceStartup < until)
                    yield return .12f;
                button.onClick.Invoke();
                Inspect("combat.map." + method);
                OrdersMessage("combat.map." + method, reply);
                yield return .1f;
            }
        }
        finally
        {
            if (manager.MapSquadSelected) legend.DeSelectSquad();
            if (m.MapUI.activeSelf) m.MapButtonClick();
        }
        yield return .3f;
    }
}
