using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

public sealed partial class QaStep
{
    // The game's B and R handlers cycle recursively. Never call them on an empty
    // or all-disabled list, even when the airfield menu is open.
    [HideFromIl2Cpp]
    private static int Choices(AirplaneControl a, bool main)
    {
        var allowed = main ? a.MainArmamentAllowed : a.SecArmamentsAllowed;
        if (allowed == null) return 0;
        int n = 0;
        for (int i = 0; i < allowed.Count; i++)
            if (allowed[i]) n++;
        return n;
    }

    [HideFromIl2Cpp]
    private void CycleAirWeapons(AirplaneControl a, AircraftLoadoutUI ui)
    {
        foreach (bool main in new[] { true, false })
        {
            int count = Choices(a, main);
            if (count < 2) continue;
            int Current() => main ? a.MainArmament : a.SecArmament;
            var display = main ? ui.MainArmamentDisplay : ui.SecArmamentDisplay;
            var shadow = main ? ui.MainArmamentDisplayShadow : ui.SecArmamentDisplayShadow;
            var names = main ? AircraftWeaponManager.Instance.MainArmamentsNames : AircraftWeaponManager.Instance.SecArmamentsNames;
            var key = main ? "B" : "R";
            int first = Current();
            for (int i = 0; i < count; i++)
            {
                if (!a.PlayerInPlane || a.flightTimeSecs >= 48 || !AircraftWeaponManager.Instance.NearAirbase ||
                    !ui.AircraftLoadMainUI.activeInHierarchy || AirplaneManager.Instance.ActiveAirplaneControl != a) break;
                int before = Current();
                if (main) ui.MainArmamentChange();
                else ui.SecArmamentChange();
                int after = Current();
                Require(after != before && after >= 0 && after < names.Count, $"Не сменилось вооружение {a.name}, {key}.");
                WorldPanel($"equipment.live.plane.{key}.{after}", ui.AircraftLoadMainUI);
                Note($"{a.name}, {key}, {before} → {after}, «{names[after]}» → «{display.text}», БК {(main ? a.MainAmmo : a.SecAmmo)}.");
                Require(display.text == shadow.text && (string.IsNullOrWhiteSpace(names[after]) ||
                    !string.IsNullOrWhiteSpace(display.text)), "Текст вооружения самолёта пуст или не совпадает с тенью.");
                if (after == first) break;
            }
        }
    }

    // Test setup only moves the on-foot character. The game has to offer the action
    // itself. Never set ActiveTank, PlayerNear, crew, fuel, HP or a key state.
    [HideFromIl2Cpp]
    private IEnumerable<float> CheckLiveTransport()
    {
        var player = PlayerMotor.Instance;
        var start = player.transform.position;
        var facing = player.transform.rotation;
        var province = ProvinceManager.Instance.ActiveProvince;
        int side = GameManager.Instance.Faction;
        bool CanApproach() => player && !player.DrivingTank && !player.Sailing && !player.Flying &&
            !player.InWheelchair && !player.OnSkiis && !player.transform.parent &&
            !PlayerStats.Instance.PlayerIsDead && !GameManager.Instance.Paused &&
            !WeaponManager.Instance.ReloadingMain && !WeaponManager.Instance.ReloadingSecondary &&
            (!ChatBot.Instance || !ChatBot.Instance.Chatting) && ProvinceManager.Instance.ActiveProvince == province;
        if (!CanApproach())
        {
            Gap("equipment.live", "Персонаж занят или находится вне стартовой точки на земле.");
            yield break;
        }

        static bool Still(Rigidbody body) => body && body.velocity.sqrMagnitude < .0025f &&
            body.angularVelocity.sqrMagnitude < .0025f;
        bool Near(Component x) => x && (x.transform.position - start).sqrMagnitude < 700f * 700f;
        void Approach(Component x, float offset)
        {
            var position = x.transform.position;
            Note($"Подвод к {x.name}, провинция {province}, от старта {(position - start).magnitude:F1} м, " +
                $"X {position.x:F1} Y {position.y:F1} Z {position.z:F1}.");
            player.transform.position = position + x.transform.right * offset + Vector3.up;
        }
        void ReturnToStart()
        {
            if (!player || player.DrivingTank || player.Flying || player.Sailing || player.transform.parent ||
                PlayerStats.Instance.PlayerIsDead || ProvinceManager.Instance.ActiveProvince != province) return;
            player.transform.position = start;
            player.transform.rotation = facing;
        }
        bool Waiting(float startTime, float realStart, float seconds) =>
            Time.time - startTime < seconds && Time.realtimeSinceStartup - realStart < seconds * 3f + 1;
        // Steam driver/flight counters advance in increments of two and are only
        // submitted at 60. Never board a previously used vehicle, even offline.
        bool GroundFree(TankControl t) => t && t.isActiveAndEnabled && !t.Destroyed && !t.Scooter &&
            t.Crew <= 0 && !t.EngineOn && t.Passive && t.driverTimeCounter == 0 &&
            t.SoldiersSimulated == 0 && t.Soldiers.Count == 0 && t.SoldiersPassiveInside.Count == 0 &&
            (!t.refBoardVehicle || t.refBoardVehicle.SoldiersOnTruck.Count == 0) &&
            t.RefTankAI && (t.RefTankAI.Faction == side || t.CivilianCarAccessibleInVietnam) &&
            t.RefTankMotor && !t.RefTankMotor.PlayerDriving && !t.RefTankMotor.UsingRoadNavi &&
            Still(t.RefTankMotor.TankRigidbody);
        // Parked aircraft also use PilotAI while waiting. The game offers E on approach.
        bool AirFree(AirplaneControl a) => a && a.isActiveAndEnabled && !a.Destroyed && a.Passive &&
            !a.PlayerInPlane && !a.EngineOn && a.flightTimeSecs == 0 && a.SoldiersSimulated == 0 &&
            a.SoldiersPickedUp.Count == 0 && a.RefAirplaneAI && a.RefAirplaneAI.Faction == side &&
            a.RefAirplaneMotor && !a.RefAirplaneMotor.PlayerExitCooldown &&
            Still(a.RefAirplaneMotor.PlaneRigidbody);
        bool ShipFree(ShipControl s) => s && s.isActiveAndEnabled && !s.Destroyed && s.Docked &&
            !s.Airlifting && s.RefShipAI && s.RefShipAI.Faction == side && s.RefShipMotor &&
            !s.RefShipMotor.PlayerSailingShip && s.PlayerInTurret == 0 && !s.refPBRControl &&
            s.SoldiersInTurrets.Count == 0 && s.SoldiersPickedUp.Count == 0 && s.BoardShipPosition &&
            s.OperateShipPosition && Still(s.ShipRigidbody);
        bool BoatFree(BoatMotor b) => b && b.isActiveAndEnabled && !b.Destroyed && !b.PlayerSailingShip &&
            b.RefBoatAI && b.RefBoatAI.Passive && b.RefBoatAI.CrewList.Count == 0 &&
            b.OperateShipPosition && Mathf.Abs(b.EngineThrottle) < .01f && Still(b.ShipRigidbody);

        // On a fresh deployment the sector enables its parked equipment over
        // multiple frames. An early empty list is not proof of an empty base.
        TankControl[] Ground() => SupplyObjects<TankControl>().Where(Near)
            .OrderBy(t => (t.transform.position - start).sqrMagnitude).ToArray();
        var tanks = Ground();
        if (Want("service") && !tanks.Any(GroundFree))
        {
            float since = Time.time, now = Time.realtimeSinceStartup;
            do
            {
                yield return .7f;
                if (!CanApproach()) { Gap("equipment.live", "Недоступно управление после загрузки базы."); yield break; }
                tanks = Ground();
                if (tanks.Any(GroundFree)) break;
            }
            while (Waiting(since, now, 18f));
            Note($"Ожидание техники базы {Time.time - since:F1} с.");
        }
        var air = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<AirplaneControl>(), false)
            .Select(x => x.Cast<AirplaneControl>()).Where(Near).OrderBy(a => (a.transform.position - start).sqrMagnitude).ToArray();
        var ships = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<ShipControl>(), false)
            .Select(x => x.Cast<ShipControl>()).Where(Near).OrderBy(s => (s.transform.position - start).sqrMagnitude).ToArray();
        var boats = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<BoatMotor>(), false)
            .Select(x => x.Cast<BoatMotor>()).Where(Near).OrderBy(b => (b.transform.position - start).sqrMagnitude).ToArray();
        Note($"В радиусе 700 м свободно / всего: наземные {tanks.Count(GroundFree)}/{tanks.Length}, " +
            $"авиация {air.Count(AirFree)}/{air.Length}, суда {ships.Count(ShipFree)}/{ships.Length}, лодки {boats.Count(BoatFree)}/{boats.Length}.");
        foreach (var t in tanks.Take(6))
            Note($"Машина {t.name}, экипаж {t.Crew}, стоянка {t.Passive}, двигатель {t.EngineOn}, сторона {t.RefTankAI?.Faction}, счётчик {t.driverTimeCounter}.");
        foreach (var a in air.Take(6))
            Note($"Авиация {a.name}, экипаж {a.Crew}, стоянка {a.Passive}, пилот {a.PilotAI}, двигатель {a.EngineOn}, сторона {a.RefAirplaneAI?.Faction}, счётчик {a.flightTimeSecs}.");

        var tu = TankUI.Instance;
        bool groundDone = false, repairSeen = false, refuelSeen = false;
        if (Want("service"))
        {
            var parked = tanks.Where(GroundFree).Where(t => (t.transform.position - start).sqrMagnitude < 290f * 290f)
                .OrderByDescending(t => t.HP < t.startHP).ThenByDescending(t => t.Tank)
                .ThenBy(t => Mathf.Abs((t.transform.position - start).magnitude - 90f)).FirstOrDefault();
            if (parked)
            {
                foreach (float step in ServicePad(parked!)) yield return step;
                ReturnToStart();
                yield return .5f;
            }
            else Gap("equipment.live.workshop", "Нет свободной машины в 290 м от базы.");
        }
        var pads = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<RepairPad>(), false)
            .Select(x => x.Cast<RepairPad>()).Where(x => x && x.isActiveAndEnabled).ToArray();
        float PadDistance(TankControl t) => pads.Where(p => p)
            .Select(p => (p.transform.position - t.transform.position).magnitude).DefaultIfEmpty(float.PositiveInfinity).Min();
        foreach (var t in tanks.Where(GroundFree).OrderByDescending(t => PadDistance(t) < 7f)
                     .ThenByDescending(t => t.HP < t.startHP).ThenByDescending(t => t.Tank).Take(2))
        {
            if (!tu || !CanApproach() || !GroundFree(t)) break;
            try
            {
                Approach(t, 3.2f);
                bool Offered() => t && t.PlayerNear && TankManager.Instance.ActiveTank == t.gameObject &&
                    tu.NearTankUI.activeInHierarchy && (player.transform.position - t.transform.position).sqrMagnitude < 25f;
                float begin = Time.time, real = Time.realtimeSinceStartup;
                while (!Offered() && Waiting(begin, real, 2.4f)) yield return .12f;
                if (!Offered() || !CanApproach() || !GroundFree(t)) continue;
                WorldPanel("equipment.live.land.enter", tu.NearTankUI);
                float hp = t.HP, fuel = t.FuelOil;
                Note($"{t.VehicleName}, класс {t.VehicleType}, прочность {hp}/{t.startHP}, топливо {fuel}, до площадки {PadDistance(t):F1} м.");
                tu.EnterTankClick();
                yield return .25f;
                if (!player.DrivingTank || !t.RefTankMotor.PlayerDriving ||
                    TankManager.Instance.ActiveTank != t.gameObject || !tu.OperateTankUI.activeInHierarchy) continue;
                WorldPanel("equipment.live.land.drive", tu.OperateTankUI);
                groundDone = true;
                if (t.FuelOil > .1f && !GameManager.Instance.Paused)
                {
                    if (!t.EngineOn) t.EngineOnOff();
                    yield return 1f;
                    if (t && player.DrivingTank && t.EngineOn && TankManager.Instance.ActiveTank == t.gameObject)
                    {
                        Inspect("equipment.live.land.engineOn");
                        fuel = Mathf.Min(fuel, t.FuelOil);
                        Note($"Мотор {t.VehicleName} запущен, остаток топлива {fuel:F4}.");
                        t.EngineOnOff();
                        Inspect("equipment.live.land.engineOff");
                    }
                }
                if (pads.Any(p => p && (p.transform.position - player.transform.position).sqrMagnitude < 49f))
                {
                    begin = Time.time;
                    real = Time.realtimeSinceStartup;
                    while (Waiting(begin, real, 12f) && player.DrivingTank && t && t.driverTimeCounter < 48 &&
                        (Time.time - begin < 3.4f || t.HP < t.startHP || t.FuelOil < 100f)) yield return .15f;
                    if (!t || !player.DrivingTank || TankManager.Instance.ActiveTank != t.gameObject) continue;
                    Note($"На ремонтной площадке: прочность {hp} → {t.HP}, топливо {fuel:F4} → {t.FuelOil:F4}, сообщения {string.Join(" / ", ActiveReplies())}.");
                    if (TankLoadoutUI.Instance && TankLoadoutUI.Instance.LoadoutMenu.activeInHierarchy)
                        WorldPanel("equipment.live.land.loadout", TankLoadoutUI.Instance.LoadoutMenu);
                    Inspect("equipment.live.land.pad");
                    repairSeen = t.HP > hp;
                    refuelSeen = t.FuelOil > fuel;
                }
            }
            finally
            {
                if (t && player.DrivingTank && TankManager.Instance.ActiveTank == t.gameObject)
                {
                    tu.ExitTankClick();
                    Note($"Выход из {t.name}, счётчик вождения {t.driverTimeCounter} с.");
                }
                ReturnToStart();
            }
            if (groundDone) break;
        }
        if (!groundDone) Gap("equipment.live.land", "Нет доступной свободной машины со штатной подсказкой посадки.");
        if (!repairSeen) Gap("equipment.live.pad", "Не зафиксирован рост прочности повреждённой машины на площадке.");
        if (!refuelSeen) Gap("equipment.live.refuel", "Не зафиксирована заправка неполного бака машины.");

        // The first one-second proximity tick after exiting may reopen the
        // prompt before the next tick notices that the player has moved away.
        if (groundDone) yield return 1.15f;
        for (int i = 0; i < 24 && tu && tu.NearTankUI.activeInHierarchy; i++) yield return .15f;
        if (Want("service"))
        {
            if (CanApproach())
                foreach (float step in CheckWrench()) yield return step;
            ReturnToStart();
            Require(CanApproach(), "После обслуживания не удалось вернуться пешком в исходную провинцию.");
            yield break;
        }

        var au = AirplaneUI.Instance;
        foreach (bool heli in new[] { true, false })
        {
            string id = heli ? "equipment.live.heli" : "equipment.live.plane";
            bool done = false;
            foreach (var a in air.Where(x => AirFree(x) && x.RefAirplaneMotor.Helicopter == heli)
                .OrderByDescending(x => x.Cobra || x.UH1C_Gunship)
                .ThenByDescending(x => heli ? 0 : Choices(x, true) + Choices(x, false)).Take(2))
            {
                if (!au || !CanApproach()) break;
                try
                {
                    Approach(a, 5f);
                    bool Offered() => a && a.PlayerNear && AirplaneManager.Instance.ActiveAirplane == a.gameObject &&
                        AirplaneManager.Instance.ActiveAirplaneControl == a && au.AirplaneNearUI.activeInHierarchy &&
                        (player.transform.position - a.transform.position).sqrMagnitude < 64f;
                    float begin = Time.time, real = Time.realtimeSinceStartup;
                    while (!Offered() && Waiting(begin, real, 2.4f)) yield return .12f;
                    if (!Offered() || !CanApproach() || !AirFree(a)) continue;
                    WorldPanel(id + ".enter", au.AirplaneNearUI);
                    au.EnterAirplane();
                    begin = Time.time;
                    real = Time.realtimeSinceStartup;
                    while (Waiting(begin, real, heli && (a.Cobra || a.UH1C_Gunship) ? 10.2f : 5.2f) && player.Flying)
                    {
                        if ((heli && HeliLoadoutUI.Instance.HeliLoadoutKeyHint.activeInHierarchy) ||
                            (!heli && AircraftLoadoutUI.Instance.AircraftLoadButtonKeyUI.activeInHierarchy)) break;
                        yield return .15f;
                    }
                    if (!a || !a.PlayerInPlane || !player.Flying || !au.AirplaneOperateUI.activeInHierarchy ||
                        AirplaneManager.Instance.ActiveAirplaneControl != a) continue;
                    WorldPanel(id + ".cockpit", au.AirplaneOperateUI);
                    done = true;
                    if (heli && HeliLoadoutUI.Instance && HeliLoadoutUI.Instance.HeliLoadoutKeyHint.activeInHierarchy)
                    {
                        WorldPanel(id + ".loadoutHint", HeliLoadoutUI.Instance.HeliLoadoutKeyHint);
                        var h = HeliLoadoutUI.Instance;
                        h.UpdateLoadoutUI();
                        au.UpdateUI();
                        h.HeliLoadoutMenu.SetActive(true);
                        h.HeliLoadoutKeyHint.SetActive(false);
                        WorldPanel(id + ".loadout", h.HeliLoadoutMenu);
                        if ((a.Cobra || a.UH1C_Gunship) && a.RefHelicopterControl && HeliLoadoutManager.Instance)
                        {
                            var control = a.RefHelicopterControl;
                            int Current() => a.Cobra ? control.CobraLoadout : control.HueyGunshipLoadout;
                            int count = a.Cobra ? 6 : 5;
                            int first = Current();
                            for (int i = 0; i < count && h.HeliLoadoutMenu.activeInHierarchy && a.PlayerInPlane &&
                                 AirplaneManager.Instance.ActiveAirplaneControl == a && a.flightTimeSecs < 48; i++)
                            {
                                int before = Current();
                                if (a.Cobra) HeliLoadoutManager.Instance.ChangeCobraLoadout();
                                else HeliLoadoutManager.Instance.ChangeHueyGunshipLoadout();
                                int after = Current();
                                WorldPanel(id + ".B." + after, h.HeliLoadoutMenu);
                                Note($"{a.name}, B, {before} → {after}, «{h.LoadoutName.text}» «{h.LoadoutInfo.text}».");
                                Require(after == before % count + 1 && h.LoadoutName.text.StartsWith($"({after})") &&
                                    h.LoadoutInfo.text.Any(c => c >= 'а' && c <= 'я'), "Не подтверждена смена комплекта вертолёта.");
                                if (after == first) break;
                                yield return .12f;
                            }
                        }
                        h.HeliLoadoutMenu.SetActive(false);
                        h.HeliLoadoutKeyHint.SetActive(true);
                    }
                    if (!heli && AircraftLoadoutUI.Instance && AircraftLoadoutUI.Instance.AircraftLoadButtonKeyUI.activeInHierarchy)
                    {
                        WorldPanel(id + ".loadoutHint", AircraftLoadoutUI.Instance.AircraftLoadButtonKeyUI);
                        if (AircraftWeaponManager.Instance.NearAirbase)
                        {
                            var l = AircraftLoadoutUI.Instance;
                            if (!a.ArmedFully) a.ReloadAmmo();
                            a.PayloadCalculation();
                            l.UpdateUI();
                            l.AircraftLoadMainUI.SetActive(true);
                            l.AircraftLoadButtonKeyUI.SetActive(false);
                            l.AircraftRearmRefuelButtonKeyUI.SetActive(false);
                            WorldPanel(id + ".loadout", l.AircraftLoadMainUI);
                            CycleAirWeapons(a, l);
                            l.AircraftLoadMainUI.SetActive(false);
                            l.AircraftLoadButtonKeyUI.SetActive(true);
                            l.AircraftRearmRefuelButtonKeyUI.SetActive(!a.ArmedFully);
                        }
                    }
                }
                finally
                {
                    if (a && player.Flying && AirplaneManager.Instance.ActiveAirplaneControl == a)
                    {
                        au.ExitAirplane();
                        Note($"Выход из {a.name}, счётчик полёта {a.flightTimeSecs} с.");
                    }
                    ReturnToStart();
                }
                if (done) break;
            }
            if (!done) Gap(id, heli ? "Нет свободного вертолёта с подсказкой посадки." : "Нет свободного самолёта с подсказкой посадки.");
        }

        var su = ShipUI.Instance;
        var sm = ShipManager.Instance;
        bool sailed = false;
        // The aircraft prompt is cleared by a periodic game check after exiting.
        for (int i = 0; i < 24 && AircraftLoadoutUI.Instance &&
            AircraftLoadoutUI.Instance.AircraftLoadButtonKeyUI.activeInHierarchy; i++) yield return .2f;
        foreach (var s in ships.Where(ShipFree).OrderByDescending(s => Want("river") && s.ShipType == 3).Take(3))
        {
            for (int i = 0; i < 20 && sm && sm.ActiveShipControl && sm.ActiveShipControl != s; i++) yield return .2f;
            if (!su || !sm || !CanApproach()) break;
            try
            {
                Approach(s, 4f);
                bool Offered() => s && s.PlayerNear && sm.ActiveShipControl == s && !sm.ActiveBoatControl &&
                    su.NearShipUI.activeInHierarchy && (player.transform.position - s.transform.position).sqrMagnitude < 100f;
                float begin = Time.time, real = Time.realtimeSinceStartup;
                while (!Offered() && Waiting(begin, real, 4.5f)) yield return .12f;
                if (!Offered() || !CanApproach() || !ShipFree(s)) continue;
                WorldPanel("equipment.live.ship.board", su.NearShipUI);
                su.BoardShip();
                yield return .1f;
                if (s) Note($"На палубе {s.ShipName}, у судна {s.PlayerNear}, выбрано {sm.ActiveShipControl == s}, " +
                    $"мостик {su.NearBridgeUI.activeInHierarchy}, стоянка {s.Docked}, дистанция {(player.transform.position - s.transform.position).magnitude:F1} м.");
                // Boarding an ATC takes the player's squad aboard, too. Verify the actual E conditions.
                if (!s || sm.ActiveShipControl != s || !s.PlayerNear || !su.NearBridgeUI.activeInHierarchy ||
                    s.RefShipMotor.PlayerSailingShip || s.PlayerInTurret != 0 ||
                    WeaponManager.Instance.ReloadingMain || WeaponManager.Instance.ReloadingSecondary ||
                    GameManager.Instance.Paused || PlayerStats.Instance.PlayerIsDead) continue;
                WorldPanel("equipment.live.ship.bridge", su.NearBridgeUI);
                su.OperateShip();
                yield return .3f;
                if (!player.Sailing || !s.RefShipMotor.PlayerSailingShip || !su.ShipInfoUI.activeInHierarchy) continue;
                WorldPanel("equipment.live.ship.controls", su.ShipInfoUI);
                Note($"Управление {s.ShipName}, «{su.ShipTypeName.text}», «{su.ShipHP.text}», «{su.ShipThrottle.text}».");
                sailed = true;
            }
            finally
            {
                if (s && player.Sailing && sm.ActiveShipControl == s) su.AnkerDown();
                ReturnToStart();
            }
            if (sailed) break;
        }
        if (!sailed)
        {
            foreach (var boat in boats.Where(BoatFree).Take(1))
            {
                if (!su || !sm || !CanApproach()) break;
                try
                {
                    Approach(boat, 2.7f);
                    bool Offered() => boat && boat.PlayerNear && sm.ActiveBoatControl == boat && !sm.ActiveShipControl &&
                        su.NearShipUI.activeInHierarchy && (player.transform.position - boat.transform.position).sqrMagnitude < 64f;
                    float begin = Time.time, real = Time.realtimeSinceStartup;
                    while (!Offered() && Waiting(begin, real, 2.6f)) yield return .12f;
                    if (!Offered() || !CanApproach() || !BoatFree(boat)) continue;
                    WorldPanel("equipment.live.boat.board", su.NearShipUI);
                    boat.PlayerBoardShip();
                    yield return .3f;
                    if (!player.Sailing || !boat.PlayerSailingShip || !su.ShipInfoUI.activeInHierarchy) continue;
                    WorldPanel("equipment.live.boat.controls", su.ShipInfoUI);
                    sailed = true;
                }
                finally
                {
                    if (boat && player.Sailing && sm.ActiveBoatControl == boat) boat.PlayerExitShip();
                    ReturnToStart();
                }
            }
        }
        if (!sailed) Gap("equipment.live.water", "Свободное судно или лодка с доступным управлением не найдены.");
        Require(!player.Flying && !player.DrivingTank && !player.Sailing && ProvinceManager.Instance.ActiveProvince == province,
            "После проверки техники не удалось вернуться пешком в исходную провинцию.");
        Note($"Проверка техники завершена. Расстояние от исходной точки {(player.transform.position - start).magnitude:F1} м.");
    }
}
