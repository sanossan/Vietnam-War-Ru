using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

public sealed partial class QaStep
{
    // The wrench uses a live ray, once a second. Only work on stationary
    // friendly vehicles and release the button if the player loses the target.
    [HideFromIl2Cpp]
    private IEnumerable<float> CheckWrench()
    {
        const string id = "equipment.live.wrench";
        var p = PlayerMotor.Instance;
        var origin = p.transform.position;
        var heading = p.transform.rotation;
        var head = p.Head.transform;
        var w = WeaponManager.Instance;
        int province = ProvinceManager.Instance.ActiveProvince;
        int side = GameManager.Instance.Faction;
        bool Ready() => SupplyOffline() && p && !p.Flying && !p.DrivingTank && !p.Sailing && !p.transform.parent &&
            !PlayerStats.Instance.PlayerIsDead && !GameManager.Instance.Paused && !p.POWWeaponsTaken &&
            !p.Eating && !w.ReloadingMain && !w.ReloadingSecondary && ProvinceManager.Instance.ActiveProvince == province;
        if (!Ready()) yield break;
        try
        {
            foreach (var x in SupplyObjects<WeaponSupply>().Where(x => x.SecondaryWeapon && x.WeaponId == 14 &&
                !x.AmmoSupply && !x.DroppedWeapon && !x.RandomSupplyVC && !x.GunshopWeapon &&
                (x.Faction == 0 || x.Faction == side) &&
                (GameManager.Instance.CareerMode ? x.RankRequiredCareerMode : x.RankRequired) <= RankManager.Instance.PlayerRank &&
                (x.transform.position - origin).sqrMagnitude <= 500f * 500f)
                .OrderBy(x => (x.transform.position - origin).sqrMagnitude).Take(4))
            {
                if (w.SecondaryWeapon == 14 || !Ready()) break;
                if (!x || !x.isActiveAndEnabled) continue;
                p.transform.position = x.transform.position + Vector3.up * .12f;
                yield return .35f;
                if (!x || !x.isActiveAndEnabled || !Ready()) continue;
                x.CheckPlayerNear();
                if (w.WeaponSupplyActive != x || !WeaponSupplyUI.Instance.WeaponSupplyDisplayUI.activeInHierarchy ||
                    ItemUI.Instance.ItemSearchUI.activeSelf || DeviceUI.Instance.DeviceMainUI.activeSelf) continue;
                WorldPanel(id + ".pickup", WeaponSupplyUI.Instance.WeaponSupplyDisplayUI);
                w.WeaponPickup();
                yield return .4f;
            }
            if (!Ready() || w.SecondaryWeapon != 14)
            {
                Gap(id, "У базы не удалось получить гаечный ключ по G.");
                yield break;
            }
            if (!w.SecondaryWeaponInHands) w.SecondaryWeaponEquip();
            yield return 1f;
            var tool = RepairToolWrench.Instance;
            if (!Ready() || !w.SecondaryWeaponInHands || !tool || !tool.isActiveAndEnabled)
            {
                Gap(id, "Гаечный ключ недоступен.");
                yield break;
            }
            var land = SupplyObjects<TankControl>().Where(t => t.RefTankAI && t.RefTankAI.Faction == side &&
                !t.Destroyed && !t.EngineOn && t.HP > 0 && t.RefTankMotor && t.RefTankMotor.TankRigidbody &&
                t.RefTankMotor.TankRigidbody.velocity.sqrMagnitude < .01f)
                .Select(t => (unit: (Component)t, lost: t.startHP - t.HP));
            var planes = SupplyObjects<AirplaneControl>().Where(a => a.RefAirplaneAI && a.RefAirplaneAI.Faction == side &&
                !a.Destroyed && !a.EngineOn && a.HP > 0 && a.RefAirplaneMotor && a.RefAirplaneMotor.PlaneRigidbody &&
                a.RefAirplaneMotor.PlaneRigidbody.velocity.sqrMagnitude < .01f)
                .Select(a => (unit: (Component)a, lost: a.StartHP - a.HP));
            var options = land.Concat(planes).Where(x => (x.unit.transform.position - origin).sqrMagnitude < 700f * 700f)
                .OrderByDescending(x => x.lost).ThenBy(x => (x.unit.transform.position - origin).sqrMagnitude).ToArray();
            Note($"Гаечный ключ. Техники на стоянке {options.Length}, с потерей более 5 ед. прочности {options.Count(x => x.lost > 5)}.");
            foreach (var (target, lost) in options.Take(10))
            {
                if (!Ready() || !w.SecondaryWeaponInHands) break;
                if (!target || !target.gameObject.activeInHierarchy) continue;
                var tank = target.TryCast<TankControl>();
                var plane = target.TryCast<AirplaneControl>();
                bool Parked() => tank ? !tank!.Destroyed && !tank.EngineOn && tank.RefTankAI.Faction == side :
                    plane && !plane!.Destroyed && !plane.EngineOn && plane.RefAirplaneAI.Faction == side;
                float Health() => tank ? tank!.HP : plane!.HP;
                if (!Parked()) continue;
                var parts = new Il2CppSystem.Collections.Generic.List<Collider>();
                target.gameObject.GetComponentsInChildren(false, parts);
                foreach (var part in parts)
                {
                    if (!part || !part.enabled || (tank ?
                        !(part.CompareTag("TankMove") || part.CompareTag("Tank")) ||
                        part.GetComponentInParent<TankControl>() != tank :
                        !part.CompareTag("Airplane") || part.GetComponentInParent<AirplaneControl>() != plane)) continue;
                    bool OnTarget() => Ready() && part && part.enabled && Parked() && tool && tool.isActiveAndEnabled &&
                        w.SecondaryWeaponInHands && w.SecondaryWeapon == 14 &&
                        Physics.Raycast(head.position + head.forward * .3f, head.forward, out RaycastHit hit, 2f) &&
                        hit.collider == part;
                    p.transform.rotation = Quaternion.LookRotation(target.transform.right);
                    var center = SupplyInteractionCenter(part);
                    var point = part.ClosestPoint(center - head.forward * 20f);
                    p.transform.position += point - (head.position + head.forward * 1.3f);
                    if (!OnTarget()) continue;
                    float before = Health();
                    Note($"Подход к {target.name} с ключом, прочность {before}, потеря {lost}.");
                    tool.WrenchRepairToolButtonDown();
                    try
                    {
                        float end = Time.realtimeSinceStartup + 6f, begin = Time.time;
                        while (Time.time - begin < 1.5f && Time.realtimeSinceStartup < end &&
                               OnTarget() && Health() == before) yield return .08f;
                    }
                    finally { if (tool) tool.WrenchRepairToolButtonUp(); }
                    if (!target) continue;
                    float after = Health();
                    if (after > before || ActiveReplies().Contains("Техника полностью отремонтирована"))
                    {
                        Note($"Гаечный ключ, {target.name}, {before} → {after}, сообщения {string.Join(" / ", ActiveReplies())}.");
                        Inspect(id + ".result");
                        if (after > before) yield break;
                        Gap(id, "Игра сообщает, что техника исправна. Рост прочности не наблюдался.");
                        yield break;
                    }
                }
            }
            Gap(id, "Не подтверждён ремонт ключом на доступной технике.");
        }
        finally
        {
            if (Ready())
            {
                if (w.SecondaryWeapon == 14 && w.SecondaryWeaponInHands) w.AllWeaponsUnEquip();
                p.transform.position = origin;
                p.transform.rotation = heading;
            }
        }
    }

    // Use H after walking away from the base. Let the game's own depot and
    // resupply timers run, including the radius check after coming back.
    [HideFromIl2Cpp]
    private IEnumerable<float> HaulConstructionSupplies(Vector3 home, Vector3 drop, int needed, string id, int maxTrips = 4)
    {
        var p = PlayerMotor.Instance;
        var w = WeaponManager.Instance;
        var m = BuildManagerVietnam.Instance;
        int province = ProvinceManager.Instance.ActiveProvince;
        bool OnFoot() => p && !p.Flying && !p.DrivingTank && !p.Sailing && !p.POWWeaponsTaken &&
            !PlayerStats.Instance.PlayerIsDead && !GameManager.Instance.Paused && !p.transform.parent &&
            ProvinceManager.Instance.ActiveProvince == province && SupplyOffline();
        if (!OnFoot() || (drop - home).sqrMagnitude > 700 * 700 || !m || !w)
        {
            Gap(id, $"Путь от базы до разгрузки {(drop - home).magnitude:F1} м, персонаж доступен {OnFoot()}.");
            yield break;
        }
        var origin = p.transform.position;
        var turn = p.transform.rotation;
        Vector3 direction = drop - home;
        direction.y = 0f;
        if (direction.sqrMagnitude < 1f) yield break;
        try
        {
            for (int trip = 1; trip <= maxTrips && OnFoot(); trip++)
            {
                if (m.SuppliesCarriedPlayer == 0)
                {
                    p.transform.position = home;
                    yield return .5f;
                    var baseHere = Vc ? BaseManagerVC.Instance.FindBaseNearestPlayer() : BaseManagerUSA.Instance.FindBaseNearestPlayer();
                    if (!baseHere || (p.transform.position - baseHere.transform.position).sqrMagnitude >= 3600f)
                    {
                        Gap(id, "При возвращении не найдена база в радиусе пополнения запасов.");
                        yield break;
                    }
                    float before = Time.time, end = Time.realtimeSinceStartup + 155f;
                    while (OnFoot() && m.SuppliesCarriedPlayer < 100 && Time.time - before < 64f &&
                           Time.realtimeSinceStartup < end) yield return .4f;
                    Note($"Снабжение на базе за {Time.time - before:F1} с, у игрока {m.SuppliesCarriedPlayer}.");
                    if (!OnFoot() || m.SuppliesCarriedPlayer == 0)
                    {
                        Gap(id, "Не удалось пополнить припасы. " + DeliveryState());
                        yield break;
                    }
                    Inspect(id + ".refill" + trip);
                }
                p.transform.position = drop;
                p.transform.rotation = Quaternion.LookRotation(direction);
                yield return .45f;
                float until = Time.realtimeSinceStartup + 9f;
                while (OnFoot() && (p.Eating || w.HealingBandage.activeSelf) && Time.realtimeSinceStartup < until)
                    yield return .25f;
                if (!OnFoot() || p.Swimming || p.Eating || w.HealingBandage.activeSelf ||
                    (drop - p.transform.position).sqrMagnitude > 16f)
                {
                    Gap(id, $"Разгрузка прервана, исходная провинция {province}, до цели {(drop - p.transform.position).magnitude:F1} м, " +
                        $"в воде {p.Swimming}, ест {p.Eating}, перевязка {w.HealingBandage.activeSelf}. " + DeliveryState());
                    yield break;
                }
                var nearest = Vc ? BaseManagerVC.Instance.FindBaseNearestPlayer() : BaseManagerUSA.Instance.FindBaseNearestPlayer();
                if (!nearest || (nearest.transform.position - p.transform.position).sqrMagnitude <= 10000f)
                {
                    Gap(id, "Ближайшая база неизвестна или место разгрузки ближе 100 м.");
                    yield break;
                }
                if (!w.ShovelInHands) w.ShovelEquip();
                yield return .15f;
                if (!OnFoot() || !w.ShovelInHands || p.Swimming ||
                    !(Vc ? WeaponsUI.Instance.ShovelUI_VC : WeaponsUI.Instance.ShovelUI_USA).activeInHierarchy)
                {
                    Gap(id, "Недоступны подсказки лопаты для разгрузки. " + DeliveryState());
                    yield break;
                }
                int carried = m.SuppliesCarriedPlayer;
                m.DropSupplies();
                w.ShovelUnEquip();
                if (m.SuppliesCarriedPlayer != 0)
                {
                    Gap(id, "После H у игрока остались припасы. " + string.Join(" / ", ActiveReplies()));
                    yield break;
                }
                int stored = 0;
                // New crates register after 4 game seconds. Old crates check
                // every 8 seconds once the player has walked back to the base.
                float dropped = Time.time, stop = Time.realtimeSinceStartup + 24f;
                while (OnFoot() && Time.realtimeSinceStartup < stop && Time.time - dropped < 9f)
                {
                    yield return .3f;
                    stored = 0;
                    foreach (var crate in m.SupplyDumpsNear)
                        if (crate && crate.DroppedByPlayer && (crate.transform.position - drop).sqrMagnitude < 15f * 15f)
                            stored += crate.Supplies;
                    if (stored > 0 && Time.time - dropped >= (trip == 1 || stored >= needed ? 4.4f : 8.4f)) break;
                }
                if (!OnFoot()) yield break;
                m.SupplyDumpsNearUpdate();
                Note($"Рейс {trip}, H, у игрока {carried} → {m.SuppliesCarriedPlayer}, в ящиках {stored} из {needed}.");
                Inspect(id + ".drop" + trip);
                if (stored >= needed || stored == 0) break;
            }
        }
        finally
        {
            if (w && w.ShovelInHands) w.ShovelUnEquip();
            if (OnFoot())
            {
                p.transform.position = origin;
                p.transform.rotation = turn;
            }
        }
    }

    private static bool LevelSite(Vector3 around, out Vector3 site)
    {
        site = Vector3.zero;
        if (!Physics.Raycast(around + Vector3.up * 45f, Vector3.down, out RaycastHit ground, 90f) ||
            !ground.transform.CompareTag("Terrain") || ground.point.y < 1f || ground.normal.y < .92f) return false;
        site = ground.point + Vector3.up * .5f;
        return true;
    }

    private static bool SupplyHome(Vector3 start, Vector3 center, out Vector3 home)
    {
        home = start;
        if ((home - center).sqrMagnitude <= 58f * 58f) return true;
        for (float distance = 15; distance <= 45; distance += 15)
            for (int j = 0; j < 12; j++)
                if (LevelSite(center + Quaternion.Euler(0, j * 30, 0) * Vector3.forward * distance, out home)) return true;
        return false;
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> ServicePad(TankControl t)
    {
        const int choice = 61;
        const string id = "equipment.live.workshop";
        var p = PlayerMotor.Instance;
        var m = BuildManagerVietnam.Instance;
        var main = GameMainUI.Instance;
        var ui = BuildVietnamUI.Instance;
        var menu = BuildUI.Instance;
        var nearest = BaseManagerUSA.Instance.FindBaseNearestPlayer();
        if (Vc || !nearest || !m || !ui || !menu || !main || !SupplyOffline())
        {
            Gap(id, "Недоступны база или управление строительством.");
            yield break;
        }
        if (menu.Build_USA_UI.activeInHierarchy || m.BuildVisualizer)
        {
            Gap(id, "Уже открыто меню строительства или выбран другой макет.");
            yield break;
        }
        if (m.SupplyCost.Count <= choice || m.BuildPrefabs.Count <= choice || !m.BuildPrefabs[choice] ||
            !m.BuildPrefabs[choice].name.Contains("RepairWorkshopLandvehicles"))
        {
            Gap(id, "На кнопке 61 нет мастерской наземной техники.");
            yield break;
        }
        var rotation = p.transform.rotation;
        var target = t.transform.position;
        int province = ProvinceManager.Instance.ActiveProvince;
        if (!SupplyHome(p.transform.position, nearest.transform.position, out var home))
        {
            Gap(id, "Нет безопасной точки на земле для пополнения запасов.");
            yield break;
        }
        Vector3 site = Vector3.zero, drop = Vector3.zero;
        for (int i = 0; i < 24; i++)
        {
            var heading = Quaternion.Euler(0, 15 * i, 0) * Vector3.forward;
            if (!LevelSite(target - heading * m.BuildPositions[choice].z, out var trial)) continue;
            bool found = false;
            for (int j = 0; j < 24; j++)
            {
                var toward = Quaternion.Euler(0, 15 * j, 0) * Vector3.forward;
                if (!LevelSite(trial + toward * 84f, out var area)) continue;
                bool tooNear = false;
                foreach (var b in BaseManagerUSA.Instance.AllBases)
                    if (b && (b.transform.position - area).sqrMagnitude < 106f * 106f) { tooNear = true; break; }
                if (tooNear || (area - home).sqrMagnitude > 700 * 700) continue;
                drop = area;
                found = true;
                break;
            }
            if (found) { site = trial; break; }
        }
        if (site == Vector3.zero) { Gap(id, "Не нашлось места для доставки припасов к машине."); yield break; }
        int price = m.SupplyCost[choice];
        Note($"Площадка рядом с {t.name}, цена {price}, склад за {(drop - site).magnitude:F1} м, база в {home}.");
        foreach (float step in HaulConstructionSupplies(home, drop, price, id)) yield return step;
        bool Ready() => t && !t.Destroyed && t.Passive && !t.EngineOn && t.Crew == 0 && !t.RefTankMotor.PlayerDriving &&
            (t.transform.position - target).sqrMagnitude < 4f && !p.Flying && !p.DrivingTank &&
            !PlayerStats.Instance.PlayerIsDead && !GameManager.Instance.Paused && SupplyOffline() &&
            !p.transform.parent && ProvinceManager.Instance.ActiveProvince == province;
        if (!Ready()) { Gap(id, "После доставки изменилась доступность техники или игрока."); yield break; }
        var origin = p.transform.position;
        try
        {
            p.transform.position = site;
            var direction = target - site;
            direction.y = 0f;
            p.transform.rotation = Quaternion.LookRotation(direction);
            float arrived = Time.time, stop = Time.realtimeSinceStartup + 24f;
            while (Ready() && Time.time - arrived < 4.5f && Time.realtimeSinceStartup < stop) yield return .25f;
            m.SupplyDumpsNearUpdate();
            if (!Ready() || p.Swimming || m.SuppliesNear < price)
            {
                Gap(id, $"Площадка недоступна, рядом {m.SuppliesNear} из {price}.");
                yield break;
            }
            int count = m.BuiltObjects.Count;
            foreach (float step in PlaceFacility(choice, id, Ready)) yield return step;
            if (m.BuiltObjects.Count != count + 1 || !Ready()) yield break;
            var pad = m.BuiltObjects[count].GetComponentInChildren<RepairPad>();
            Require(pad, "В построенной мастерской нет ремонтной площадки.");
            Note($"До машины от ремонтной площадки {(pad!.transform.position - t.transform.position).magnitude:F1} м.");
        }
        finally
        {
            if (Ready())
            {
                p.transform.position = origin;
                p.transform.rotation = rotation;
            }
        }
    }

    // Both the service bay and the new base go through a visible, interactable
    // construction button. Check the preview and the actual cost independently.
    [HideFromIl2Cpp]
    private IEnumerable<float> PlaceFacility(int choice, string id, Func<bool> ready)
    {
        var m = BuildManagerVietnam.Instance;
        var w = WeaponManager.Instance;
        var ui = BuildVietnamUI.Instance;
        var main = GameMainUI.Instance;
        var menu = BuildUI.Instance;
        var panel = Vc ? menu.Build_VC_UI : menu.Build_USA_UI;
        bool rootWasOpen = main.BuildUI.activeSelf;
        int price = m.SupplyCost[choice];
        if (!ready() || panel.activeInHierarchy || m.BuildVisualizer || !SupplyOffline() || price <= 0 ||
            m.SuppliesNear < price || PlayerMotor.Instance.Swimming)
        {
            Gap(id, $"Недоступна постройка {choice}, рядом {m.SuppliesNear} из {price}.");
            yield break;
        }
        try
        {
            if (!w.ShovelInHands) w.ShovelEquip();
            yield return .15f;
            if (!w.ShovelInHands || !(Vc ? WeaponsUI.Instance.ShovelUI_VC : WeaponsUI.Instance.ShovelUI_USA).activeInHierarchy)
            {
                Gap(id, "Лопата недоступна на месте строительства.");
                yield break;
            }
            main.BuildUI.SetActive(true);
            panel.SetActive(true);
            ui.StartCoroutine("MainTimer");
            ui.UpdateSuppliesUI();
            yield return .12f;
            var buttons = SupplyButtons(panel);
            string key = "BuildButton" + choice;
            for (int i = 0; i < (Vc ? 1 : 2) && !buttons.ContainsKey(key) &&
                buttons.TryGetValue("ChangeBuildMenuPage", out var next); i++)
            {
                next.onClick.Invoke();
                yield return .12f;
                buttons = SupplyButtons(panel);
            }
            if (!buttons.TryGetValue(key, out var build))
            {
                Gap(id, $"Кнопка {key} недоступна.");
                yield break;
            }
            ui.BuildInfo(choice);
            WorldPanel(id + ".cost", panel);
            build.onClick.Invoke();
            yield return .4f;
            if (!ready() || !m.BuildVisualizer || m.ActiveBuildId != choice || !w.ShovelInHands ||
                PlayerMotor.Instance.Swimming || !SupplyOffline())
            {
                Gap(id, $"Не подтверждены условия размещения постройки {choice}.");
                yield break;
            }
            m.SupplyDumpsNearUpdate();
            int balance = ConstructionBalance(m), buildings = m.BuiltObjects.Count;
            m.Build(choice);
            int spent = balance - ConstructionBalance(m);
            if (m.BuiltObjects.Count != buildings + 1) { Gap(id, $"Постройка {choice} не появилась."); yield break; }
            Note($"Постройка {choice}, {m.BuiltObjects[buildings].name}, списано {spent} из {price}.");
            Require(m.BuiltPrefabIDs[buildings] == choice && spent == price, $"Не совпали объект или расход на строительство {choice}.");
            Inspect(id + ".built");
        }
        finally
        {
            if (panel.activeSelf) ui.BuildBackButton();
            main.BuildUI.SetActive(rootWasOpen);
            if (w.ShovelInHands) w.ShovelUnEquip();
        }
    }
}
