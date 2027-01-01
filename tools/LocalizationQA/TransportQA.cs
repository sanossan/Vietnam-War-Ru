using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class QaStep
{
    // Both the price and its parent panel are hidden in the civilian scene.
    // Check the actual field without invoking a purchase or changing cash.
    [HideFromIl2Cpp]
    private void PreviewCarPrice()
    {
        var ui = TankUI.Instance;
        if (!ui || !ui.CarBuyPriceKey || !ui.CarForSaleUI)
        {
            Gap("equipment.tank.price", "На карте США нет поля цены автомобиля.");
            return;
        }
        var price = ui.CarBuyPriceKey;
        bool visible = price.gameObject.activeSelf;
        string original = price.text;
        try
        {
            price.gameObject.SetActive(true);
            price.text = "B: Buy M151A1 Jeep 345$";
            Require(price.text == "B: купить Джип M151A1 за 345 $", "Потеряны модель или цена машины.");
            Preview("equipment.tank.price", ui.CarForSaleUI, (price, "B: Buy Dosh Coronal Conv. 1250$"));
        }
        finally
        {
            price.text = original;
            price.gameObject.SetActive(visible);
        }
    }

    // An unsolicited operation offer can stay on screen while the player opens either menu.
    // Capture both panels together. A panel-only measurement would miss this overlap.
    [HideFromIl2Cpp]
    private void PreviewOperationOffer(GameObject menu, string id)
    {
        if (!menu) return;
        var caption = KeyHintsUI.Instance?.OperationText;
        var prompt = KeyHintsUI.Instance?.OperationAvailable;
        if (!caption || !prompt)
        {
            Gap(id, "Не найдена панель приглашения на операцию.");
            return;
        }
        bool wasOpen = prompt!.activeSelf, active = menu.activeSelf;
        string old = caption!.text;
        try
        {
            menu.SetActive(true);
            prompt.SetActive(true);
            caption.text = "Volunteer for Operation Junction City";
            if (!caption.isActiveAndEnabled || !menu.activeInHierarchy)
                Gap(id, "Приглашение и меню не видны одновременно.");
            else
            {
                Require(caption.text.Contains("Джанкшен-Сити"), "Нет перевода названия операции в приглашении.");
                Inspect(id, true);
            }
        }
        finally
        {
            caption.text = old;
            prompt.SetActive(wasOpen);
            menu.SetActive(active);
        }
    }

    // Exercise the fixed separation between the aircraft name and the two
    // radio replies that previously shared the title's screen coordinates.
    [HideFromIl2Cpp]
    private void PreviewBoardingReplies(AirplaneUI plane)
    {
        var q = QuickTextUI.Instance;
        if (!q || !plane.AirplaneNearUI || !plane.AircraftNearName) return;
        var samples = new[] {
            (plane.AirplaneNearUI, plane.AircraftNearName, "CH-47 Chinook"),
            (q.QuickTextLine3DisplayUI, q.QuickTextLine3Display, "Cobra inbound..."),
            (q.QuickTextLine4DisplayUI, q.QuickTextLine4Display, "Reinforcements inbound") };
        var saved = samples.Select(v => (v.Item1.activeSelf, v.Item2.text)).ToArray();
        try
        {
            foreach (var (panel, label, value) in samples)
            {
                panel.SetActive(true);
                label.text = value;
            }
            if (samples.All(v => v.Item2.isActiveAndEnabled))
                Inspect("equipment.air.boardingReplies", true);
            else Gap("equipment.air.boardingReplies", "Не все надписи видны при посадке.");
        }
        finally
        {
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i].Item2.text = saved[i].text;
                samples[i].Item1.SetActive(saved[i].activeSelf);
            }
        }
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> CheckTransport()
    {
        var planeUI = AirplaneUI.Instance;
        if (planeUI)
        {
            Preview("equipment.air.enter", planeUI.AirplaneNearUI);
            Preview("equipment.air.an2", planeUI.AirplaneNearUI, (planeUI.AircraftNearName, "AN-2 Mod."));
            Preview("equipment.air.an2Cockpit", planeUI.AirplaneOperateUI, (planeUI.NameText, "AN-2"));
            PreviewBoardingReplies(planeUI);
            Preview("equipment.air.payload", planeUI.AirplaneOperateUI,
                (planeUI.BombAmmoText, "128"), (planeUI.RocketAmmoText, "150"),
                (planeUI.SecArmamentNameText, "M5 40mm"));
            Preview("equipment.air.rocketWP", planeUI.AirplaneOperateUI, (planeUI.SecArmamentNameText, "Hydra WP"));
            // Only show the two existing panels. Do not put the player in a
            // falling state or deploy the parachute.
            var hint = KeyHintsUI.Instance?.ParashuteHint;
            if (hint)
            {
                var plane = planeUI.AirplaneOperateUI;
                bool open = plane.activeSelf, visible = hint!.activeSelf;
                try
                {
                    plane.SetActive(true);
                    hint.SetActive(true);
                    if (plane.activeInHierarchy && hint.activeInHierarchy)
                        Inspect("equipment.air.parachute", true);
                    else Gap("equipment.air.parachute", "Подсказка парашюта и органы управления не показаны вместе.");
                }
                finally
                {
                    hint.SetActive(visible);
                    plane.SetActive(open);
                }
            }
        }
        var ship = ShipUI.Instance;
        var ground = TankUI.Instance;
        if (ship)
        {
            Preview("equipment.ship.enter", ship.NearShipUI);
            Preview("equipment.ship.bridge", ship.NearBridgeUI);
            Preview("equipment.ship.command", ship.ShipInfoUI, (ship.ShipTypeName, "Command & Communication"));
            Preview("equipment.ship.patrol", ship.ShipInfoUI, (ship.ShipTypeName, "Coastal Patrol Boat"));
            if (ship.SailingShipUI && ship.BowGateATCButton)
            {
                bool open = ship.BowGateATCButton.activeSelf;
                try
                {
                    ship.BowGateATCButton.SetActive(true);
                    Preview("equipment.ship.atc", ship.SailingShipUI);
                }
                finally { ship.BowGateATCButton.SetActive(open); }
            }
            // The ramps in the river flotilla can be within five metres of a jeep.
            if (ground && ground.NearTankUI && ship.NearShipUI)
            {
                bool land = ground.NearTankUI.activeSelf, water = ship.NearShipUI.activeSelf;
                try
                {
                    ground.NearTankUI.SetActive(true);
                    ship.NearShipUI.SetActive(true);
                    Inspect("equipment.ship.boarding", true);
                }
                finally
                {
                    ground.NearTankUI.SetActive(land);
                    ship.NearShipUI.SetActive(water);
                }
            }
        }
        if (ground)
        {
            Preview("equipment.tank.t55", ground.OperateTankUI, (ground.VehicleName, "T55"));
            if (ground.VehicleType && ground.VehicleName)
            {
                var type = ground.VehicleType.gameObject;
                bool enabled = type.activeSelf;
                string model = ground.VehicleName.text;
                try
                {
                    type.SetActive(true);
                    ground.VehicleName.text = "M551";
                    Preview("equipment.tank.light", ground.OperateTankUI, (ground.VehicleType, "LT"));
                    ground.VehicleName.text = "Cat D7";
                    Preview("equipment.tank.plow", ground.OperateTankUI, (ground.VehicleType, "Bulldozer"));
                    Preview("equipment.tank.medical", ground.OperateTankUI,
                        (ground.VehicleName, "M557 ATV"), (ground.VehicleType, "ATV"));
                    Preview("equipment.tank.car", ground.OperateTankUI,
                        (ground.VehicleName, "Dosh Coronal Conv."), (ground.VehicleType, "Car"));
                }
                finally
                {
                    ground.VehicleName.text = model;
                    type.SetActive(enabled);
                }
            }
        }
        var guns = WeaponsUI.Instance;
        if (guns && guns.ScopeRangeSetting && guns.ScopeZoom)
            Preview("equipment.scope", guns.ScopeRangeSetting.transform.parent.gameObject,
                (guns.ScopeRangeSetting, "Range: 1200m"), (guns.ScopeZoom, "Zoom: 9x"));
        if (guns)
        {
            foreach (var (tool, hp) in new[] { ("wrench", guns.WrenchToolVehicleHP), ("weld", guns.WeldingToolVehicleHP) })
            {
                if (!hp) { Gap("equipment.transport." + tool, "Нет индикатора прочности."); continue; }
                var hidden = new List<GameObject>();
                string original = hp.text;
                for (var parent = hp.transform; parent && !parent.gameObject.activeInHierarchy; parent = parent.parent)
                    if (!parent.gameObject.activeSelf) hidden.Add(parent.gameObject);
                try
                {
                    for (int i = hidden.Count - 1; i >= 0; i--) hidden[i].SetActive(true);
                    hp.text = "125HP";
                    Require(hp.isActiveAndEnabled && hp.text == "125", "Не переведено значение прочности для " + tool);
                    WorldPanel("equipment.transport." + tool, hp.transform.parent.gameObject, true);
                }
                finally
                {
                    hp.text = original;
                    foreach (var panel in hidden) panel.SetActive(false);
                }
            }
        }
        var tank = TankLoadoutUI.Instance;
        if (tank && tank.LoadoutMenu && tank.LoadoutName && tank.LoadoutInfo)
        {
            var menu = tank.LoadoutMenu;
            bool wasOpen = menu.activeSelf;
            string title = tank.LoadoutName.text, info = tank.LoadoutInfo.text;
            try
            {
                if (menu.activeInHierarchy) WorldPanel("equipment.tank.current", menu);
                menu.SetActive(true);
                for (int i = 0; i < 4; i++)
                {
                    // This handler only formats the two labels. Key B would also change ammunition.
                    tank.UpdateLoadoutUI(i);
                    WorldPanel($"equipment.tank.loadout{i}", menu, true);
                    foreach (var field in new[] { tank.LoadoutName, tank.LoadoutInfo })
                        Require(field.text.Any(c => c >= 'А' && c <= 'я'),
                            $"Не переведён вариант танка {i} / {field.name} — {field.text}");
                }
            }
            finally
            {
                tank.LoadoutName.text = title;
                tank.LoadoutInfo.text = info;
                menu.SetActive(wasOpen);
            }
        }
        else Gap("equipment.tank.loadout", "Нет панели выбора боекомплекта танка.");
        yield return 0;

        var aircraft = AircraftLoadoutUI.Instance;
        if (aircraft && aircraft.AircraftLoadMainUI)
        {
            if (aircraft.AircraftLoadMainUI.activeInHierarchy)
                WorldPanel("equipment.air.current", aircraft.AircraftLoadMainUI);
            Preview("equipment.air.loadout", aircraft.AircraftLoadMainUI,
                (aircraft.MainArmamentDisplay, "Mk82 GP 500lb Snakeye"),
                (aircraft.MainArmamentDisplayShadow, "Mk82 GP 500lb Snakeye"),
                (aircraft.SecArmamentDisplay, "Zuni 127mm"),
                (aircraft.SecArmamentDisplayShadow, "Zuni 127mm"),
                (aircraft.EquipmentDisplay, "Fuel Tank 600gal"),
                (aircraft.EquipmentDisplayShadow, "Fuel Tank 600gal"),
                (aircraft.TotalPayloadMaxDisplay, "Total Payload (6000lb): "),
                (aircraft.TotalPayloadMaxDisplayShadow, "Total Payload (6000lb): "),
                (aircraft.TotalPayloadDisplay, "1850"),
                (aircraft.TotalPayloadDisplayShadow, "1850"));
            Preview("equipment.air.phosphorus", aircraft.AircraftLoadMainUI,
                (aircraft.SecArmamentDisplay, "Hydra 70 WP"), (aircraft.SecArmamentDisplayShadow, "Hydra 70 WP"));
            if (!Vc)
            {
                PreviewOperationOffer(aircraft.AircraftLoadMainUI, "equipment.air.offer");
                if (ArmourerUI.Instance) PreviewOperationOffer(ArmourerUI.Instance.ArmourerMainUI, "equipment.armourer.offer");
            }
        }
        else Gap("equipment.air.loadout", "Нет меню вооружения самолёта.");

        var heli = HeliLoadoutUI.Instance;
        if (heli && heli.HeliLoadoutMenu)
        {
            if (heli.HeliLoadoutMenu.activeInHierarchy)
                WorldPanel("equipment.heli.current", heli.HeliLoadoutMenu);
            // Mirror each real pairing from HeliLoadoutUI, without changing the active vehicle.
            foreach (var (id, name, info) in new[] {
                ("cobra1", "(1) Standard Loadout:", "7.62mm +40mm +52 rockets"),
                ("cobra2", "(2) Dual Grenade Launchers:", "2x 40mm +38 rockets"),
                ("cobra3", "(3) Rocket Artillery:", "2x 7.62mm +76 rockets"),
                ("cobra4", "(4) Heavy Turret MG:", "20mm +28 rockets"),
                ("cobra5", "(5) Heavy MG side mount:", "2x 40mm +20mm side mount"),
                ("cobra6", "(6) Dart rockets:", "7.62mm +40mm +52 Flech. rockets"),
                ("huey1", "(1) Standard Loadout:", "2x 7.62mm MG +14 rockets"),
                ("huey2", "(2) Grenade Launcher:", "2x 7.62mm MG +40mm Grenades"),
                ("huey3", "(3) Dual Heavy MG:", "2x 20mm MG"),
                ("huey4", "(4) Rocket Artillery:", "38 rockets"),
                ("huey5", "(5) Dart rockets:", "2x 7.62mm MG +14 Flech. rockets")
            })
                Preview("equipment.heli." + id, heli.HeliLoadoutMenu,
                    (heli.LoadoutName, name), (heli.LoadoutInfo, info));
        }
        else Gap("equipment.heli", "Нет панели вооружения вертолёта.");
        yield return 0;

        var service = CarRepairServiceUI.Instance;
        if (service && service.MenuMainUI)
        {
            if (service.MenuMainUI.activeInHierarchy) WorldPanel("equipment.garage.current", service.MenuMainUI);
            else Preview("equipment.garage", service.MenuMainUI);
        }
        var q = QuickTextUI.Instance;
        if (q)
        {
            // SetColorText would discard the previous messages and restart the game timers.
            foreach (var (id, message) in new[] {
                ("repairing", "Repairing Vehicle..."),
                ("service", "Rearmed, Refueled & Repaired"),
                ("refueled", "Refueling completed"),
                ("repaired", "Repairs Completed"),
                ("wrenchTank", "Vehicle +5HP"),
                ("wrenchAir", "Aircraft +5HP"),
                ("repair", "Vehicle Repaired: -41$"),
                ("inspect", "Boat Inspected +15XP"),
                ("moving", "Can't enter moving vehicle"),
                ("fuel", "Vehicle Refueled: -24$")
            })
                Preview("equipment.transport." + id, q.QuickTextColorDisplayUI,
                    (q.QuickTextColorDisplay, message));
        }
        else Gap("equipment.transport.messages", "Нет панели сообщений о технике.");
        Gap("equipment.transport", "Проверить действия в движении и в полёте. Наземные проверки проходят на стоянке.");
    }
}
