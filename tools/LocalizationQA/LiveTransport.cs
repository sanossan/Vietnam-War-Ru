using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

public sealed partial class QaStep
{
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

        var tanks = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<TankControl>(), false)
            .Select(x => x.Cast<TankControl>()).Where(Near).OrderBy(t => (t.transform.position - start).sqrMagnitude).ToArray();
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
        bool groundDone = false, repairSeen = false;
        var pads = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<RepairPad>(), false)
            .Select(x => x.Cast<RepairPad>()).Where(x => x && x.isActiveAndEnabled).ToArray();
        foreach (var t in tanks.Where(GroundFree).OrderByDescending(t => pads.Any(p =>
                     (p.transform.position - t.transform.position).sqrMagnitude < 49f)).ThenByDescending(t => t.Tank).Take(2))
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
                tu.EnterTankClick();
                yield return .25f;
                if (!player.DrivingTank || !t.RefTankMotor.PlayerDriving ||
                    TankManager.Instance.ActiveTank != t.gameObject || !tu.OperateTankUI.activeInHierarchy) continue;
                WorldPanel("equipment.live.land.drive", tu.OperateTankUI);
                groundDone = true;
                if (pads.Any(p => p && (p.transform.position - player.transform.position).sqrMagnitude < 49f))
                {
                    float hp = t.HP, fuel = t.FuelOil;
                    begin = Time.time;
                    real = Time.realtimeSinceStartup;
                    while (Waiting(begin, real, 2.3f) && player.DrivingTank) yield return .15f;
                    Note($"На ремонтной площадке: прочность {hp} → {t.HP}, топливо {fuel} → {t.FuelOil}.");
                    if (TankLoadoutUI.Instance && TankLoadoutUI.Instance.LoadoutMenu.activeInHierarchy)
                        WorldPanel("equipment.live.land.loadout", TankLoadoutUI.Instance.LoadoutMenu);
                    Inspect("equipment.live.land.pad");
                    repairSeen = t.HP > hp && t.FuelOil > fuel;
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
        if (!repairSeen) Gap("equipment.live.pad", "Проверить повреждённую машину с неполным баком на ремонтной площадке.");

        // TankControl checks distance on a timer. Wait for the exit prompt to expire.
        for (int i = 0; i < 24 && tu && tu.NearTankUI.activeInHierarchy; i++) yield return .15f;

        var au = AirplaneUI.Instance;
        foreach (bool heli in new[] { true, false })
        {
            string id = heli ? "equipment.live.heli" : "equipment.live.plane";
            bool done = false;
            foreach (var a in air.Where(x => AirFree(x) && x.RefAirplaneMotor.Helicopter == heli)
                .OrderByDescending(x => x.Cobra || x.UH1C_Gunship).Take(2))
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
                    while (Waiting(begin, real, heli && (a.Cobra || a.UH1C_Gunship) ? 10.2f : 4.2f) && player.Flying)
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
        foreach (var s in ships.Where(ShipFree).Take(1))
        {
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
                yield return .2f;
                // Boarding an ATC takes the player's squad aboard, too. Verify the actual E conditions.
                if (!s || sm.ActiveShipControl != s || !s.PlayerNear || !su.NearBridgeUI.activeInHierarchy ||
                    !s.Docked || s.RefShipMotor.PlayerSailingShip || s.PlayerInTurret != 0 ||
                    WeaponManager.Instance.ReloadingMain || WeaponManager.Instance.ReloadingSecondary ||
                    GameManager.Instance.Paused || PlayerStats.Instance.PlayerIsDead) continue;
                WorldPanel("equipment.live.ship.bridge", su.NearBridgeUI);
                su.OperateShip();
                yield return .3f;
                if (!player.Sailing || !s.RefShipMotor.PlayerSailingShip || !su.ShipInfoUI.activeInHierarchy) continue;
                WorldPanel("equipment.live.ship.controls", su.ShipInfoUI);
                sailed = true;
            }
            finally
            {
                if (s && player.Sailing && sm.ActiveShipControl == s) su.AnkerDown();
                ReturnToStart();
            }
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
