using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class QaStep
{
    // The scene's command board and supply crates are TextMesh objects outside
    // the screen canvas. Their getters are stripped from the interop assembly.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr MeshGetter(IntPtr mesh);

    private static MeshGetter? MeshProperty(string property)
    {
        var address = IL2CPP.il2cpp_resolve_icall("UnityEngine.TextMesh::get_" + property + "()");
        return address == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<MeshGetter>(address);
    }

    private static readonly MeshGetter? BoardText = MeshProperty("text");
    private static readonly MeshGetter? BoardFont = MeshProperty("font");

    private static string BoardValue(TextMesh? label)
    {
        if (!label || !label!.gameObject.activeInHierarchy || BoardText == null) return "";
        var text = IL2CPP.Il2CppStringToManaged(BoardText(label.Pointer)) ?? "";
        if (text.Any(c => c >= 0x400 && c <= 0x4ff))
        {
            var address = BoardFont?.Invoke(label.Pointer) ?? IntPtr.Zero;
            Require(address != IntPtr.Zero, $"Не найден шрифт надписи {label.name}.");
            var font = new Font(address);
            Require(text.Where(c => c >= 0x400 && c <= 0x4ff).All(c => font.HasCharacter(c)),
                $"Неполная кириллица на табло {label.name} — {text}");
        }
        return text;
    }

    // TextMesh is rendered in the world. Store its bounds in metres in the
    // board's own axes, separately from the 1920 x 1080 Canvas measurements.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void BoundsGetter(IntPtr renderer, out Bounds bounds);

    private static BoundsGetter? GetBounds()
    {
        var address = IL2CPP.il2cpp_resolve_icall("UnityEngine.Renderer::get_bounds_Injected(UnityEngine.Bounds&)");
        return address == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<BoundsGetter>(address);
    }

    private static readonly BoundsGetter? MeshBounds = GetBounds();

    private void BoardBox(BaseCommandPanel panel, TextMesh label, string value, int offer = -1)
    {
        var renderer = label.GetComponent<MeshRenderer>();
        if (!renderer || MeshBounds == null) return;
        MeshBounds(renderer.Pointer, out var bounds);
        var axes = panel.VehicleName.transform;
        var delta = bounds.center - axes.position;
        var e = bounds.extents;
        float Half(Vector3 v) => Mathf.Abs(v.x) * e.x + Mathf.Abs(v.y) * e.y + Mathf.Abs(v.z) * e.z;
        var x = Vector3.Dot(delta, axes.right);
        var y = Vector3.Dot(delta, axes.up);
        // Renderer.bounds is axis-aligned in the world. Projecting it straight
        // back onto a tilted board inflates the height of long lines. Undo the
        // two projections for a flat text mesh before comparing adjacent rows.
        var right = label.transform.right;
        var up = label.transform.up;
        float c = Mathf.Abs(right.x * up.x) + Mathf.Abs(right.y * up.y) + Mathf.Abs(right.z * up.z);
        if (c >= .98f) { Gap("equipment.board", "Слишком острый угол для замера " + label.name); return; }
        float w = (Half(right) - c * Half(up)) / (1 - c * c);
        float h = (Half(up) - c * Half(right)) / (1 - c * c);
        float Extent(Vector3 v) => Mathf.Abs(Vector3.Dot(v, right)) * w + Mathf.Abs(Vector3.Dot(v, up)) * h;
        var dx = Extent(axes.right);
        var dy = Extent(axes.up);
        Emit(new {type="note", message="Табло, границы надписи " + label.name, offer, field=label.name,
            value, depth=Vector3.Dot(delta, axes.forward), alignment=Vector3.Dot(label.transform.forward, axes.forward),
            box=new[] {x - dx, y - dy, x + dx, y + dy}});
    }

    private IEnumerable<float> CheckBoardOffers(BaseCommandPanel panel, bool air, Func<bool> ready)
    {
        // The VC panel does not offer a helicopter selector.
        if (air && Vc) yield break;
        var m = BaseCommandManager.Instance;
        var ui = DeviceUI.Instance;
        string id = "equipment.board." + (air ? "heli" : "land");
        var change = SupplyObjects<Device>().FirstOrDefault(d => d.refBaseCommandPanelVehicleChange &&
            !d.refBaseCommandPanelVehicleChange.LandVehicleCrew && d.refBaseCommandPanelVehicleChange.Helipad == air &&
            (d.transform.position - panel.transform.position).sqrMagnitude < 15 * 15);
        var points = air ? m.HeliPointCosts : Vc ? m.VehiclePointCostsVC : m.VehiclePointCosts;
        var fuels = air ? m.HeliFuelCost : Vc ? m.VehicleFuelCostVC : m.VehicleFuelCost;
        var models = air ? m.HeliNames : Vc ? m.VehicleNamesVC : m.VehicleNames;
        var name = air ? panel.HeliName : panel.VehicleName;
        var cost = air ? panel.HeliCost : panel.VehicleCost;
        var fuel = air ? panel.HeliFuelCost : panel.VehicleFuelCost;
        if (!ui || !change || !name || !cost || !fuel || models.Count == 0 ||
            points.Count != models.Count || fuels.Count != models.Count)
        {
            Gap(id, "Недоступны кнопка выбора модели и цены.");
            yield break;
        }
        int Current() => air ? m.HeliRequested : m.VehicleRequested;
        int original = Current();
        var seen = new List<string>();
        for (int i = 0; i < models.Count && ready(); i++)
        {
            foreach (float t in AimCommand(change!)) yield return t;
            if (!ready() || !CommandInReach(change!)) break;
            if (i == 0) WorldPanel(id, ui.DeviceMainUI);
            ui.TurnDeviceOnOff();
            yield return .18f;
            int k = Current();
            if (k != (original + i + 1) % models.Count) break;
            string model = BoardValue(name);
            seen.Add(model);
            foreach (var t in new[] {name, cost, fuel}) BoardBox(panel, t, BoardValue(t), k);
            if (model.Length == 0 || BoardValue(cost) != "Очки: " + points[k] ||
                BoardValue(fuel) != "Топливо: " + fuels[k])
                Gap(id, "Не совпали данные панели для " + models[k] + " — " + model);
        }
        Note($"{id} — проверено {seen.Count} из {models.Count}. " + string.Join(" / ", seen));
        if (seen.Count != models.Count || Current() != original) Gap(id, "Не подтверждён полный цикл выбора моделей.");
    }

    private IEnumerable<float> ReadCommandBoard(BaseCommandPanel panel, Func<bool> ready)
    {
        var fields = new Il2CppSystem.Collections.Generic.List<TextMesh>();
        panel.GetComponentsInChildren(false, fields);
        int translated = 0;
        var values = new List<string>();
        foreach (var t in fields)
        {
            var value = BoardValue(t);
            if (string.IsNullOrWhiteSpace(value)) continue;
            BoardBox(panel, t, value);
            if (value.Any(c => c >= 0x400 && c <= 0x4ff)) translated++;
            if (value.Any(char.IsLetter)) values.Add(t.name + "=" + value.Replace('\n', ' '));
        }
        Note($"Табло базы, кириллица в {translated} полях из {fields.Count}. " + string.Join(" / ", values));
        if (!BoardValue(panel.RationsNeededToSpawn).Contains("пайков") ||
            !BoardValue(panel.ElectricityGenCapacity).Contains("кВт"))
            Gap("equipment.board", "На табло не подтверждены пайки и мощность генератора.");
        if (MeshBounds == null) Gap("equipment.board", "Недоступны границы надписей в мире.");
        PreviewOrderNotice();
        var p = PlayerMotor.Instance;
        var stand = p.transform.position;
        var turn = p.transform.rotation;
        try
        {
            foreach (bool air in new[] { false, true })
                if (ready())
                    foreach (float t in CheckBoardOffers(panel, air, ready)) yield return t;
        }
        finally
        {
            if (ready()) { p.transform.position = stand; p.transform.rotation = turn; }
        }
    }

    // Three request lines can follow a battle report. Check the combined HUD
    // in the actual stronghold, without issuing an order or starting timers.
    private void PreviewOrderNotice()
    {
        var q = QuickTextUI.Instance;
        if (!q) return;
        var panels = new[] {q.QuickTextDisplayUI, q.QuickTextLine2DisplayUI, q.QuickTextLine3DisplayUI,
            q.QuickTextLine4DisplayUI, q.QuickTextLine5DisplayUI};
        var lines = new[] {q.QuickTextDisplay, q.QuickTextLine2Display, q.QuickTextLine3Display,
            q.QuickTextLine4Display, q.QuickTextLine5Display};
        if (panels.Any(p => !p) || lines.Any(l => !l)) return;
        var samples = new[] {"Reinforcements are not ready yet", "Reinforcement points -110", "Fuel -16",
            "Helicopter inbound...", "Vehicle is inbound..."};
        var active = panels.Select(p => p.activeSelf).ToArray();
        var saved = lines.Select(l => l.text).ToArray();
        try
        {
            for (int i = 0; i < lines.Length; i++)
            {
                panels[i].SetActive(true);
                lines[i].text = samples[i];
            }
            Inspect("equipment.board.notifications", true);
        }
        finally
        {
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i].text = saved[i];
                panels[i].SetActive(active[i]);
            }
        }
    }

    // Warehouse and helipad supply fuel, the land workshop accepts vehicle
    // requests. Medical tents and a radio mast generate reinforcement points.
    private int[] DeliveryBuildings() => Vc
        ? new[] { 100, 102, 113, 116, 104, 116, 116 }
        : new[] { 50, 12, 61, 13, 53, 13, 13 };

    private static bool DeliverySite(Vector3 center, List<Vector3> occupied, float offset,
        out Vector3 stand, out Vector3 direction)
    {
        stand = direction = Vector3.zero;
        // The player must stay in range of the crates and the command tent.
        foreach (float radius in new[] { 42f, 60f, 28f })
            for (int i = 0; i < 24; i++)
            {
                var heading = Quaternion.Euler(0, i * 15, 0) * Vector3.forward;
                if (!LevelSite(center + heading * radius, out var point) ||
                    occupied.Any(x => (x - point).sqrMagnitude < 24f * 24f) ||
                    !LevelSite(point - heading * offset, out var feet) || Mathf.Abs(feet.y - point.y) > 2f)
                    continue;
                if (!LevelSite(point + heading * 9f, out var next) || Mathf.Abs(next.y - point.y) > 3f) continue;
                stand = feet;
                direction = heading;
                return true;
            }
        return false;
    }

    private static string DeliveryState()
    {
        var stats = PlayerStats.Instance;
        var p = PlayerMotor.Instance;
        var bases = BaseCommandManager.Instance;
        return $"Здоровье {stats.Health}, погиб {stats.PlayerIsDead}, плен {p.POWWeaponsTaken}, " +
            $"в транспорте {p.Flying || p.Sailing || p.DrivingTank || p.transform.parent}, " +
            $"пауза {GameManager.Instance.Paused}, провинция {ProvinceManager.Instance.ActiveProvince}, " +
            $"баз {(bases ? bases.Bases.Count : 0)}, Steam отключён {SupplyOffline()}.";
    }

    private IEnumerable<float> CheckBaseDelivery(Vector3 origin)
    {
        const string id = "equipment.delivery";
        var command = BaseCommandManager.Instance;
        var m = BuildManagerVietnam.Instance;
        var p = PlayerMotor.Instance;
        var clock = TimeManager.Instance;
        if (!command || command.Bases.Count != 1 || !command.Bases[0] || !m || !p || !clock ||
            command.VehiclesSpawned.Count != 0 || command.HelisSpawned.Count != 0)
        {
            Gap(id, "Требуется новый командный пункт без ранее заказанной техники.");
            yield break;
        }
        int province = ProvinceManager.Instance.ActiveProvince;
        var center = command.Bases[0].transform.position;
        var stand = p.transform.position;
        var rotation = p.transform.rotation;
        bool Ready() => command && command.Bases.Count == 1 && command.Bases[0] && SupplyOffline() &&
            !PlayerStats.Instance.PlayerIsDead && !GameManager.Instance.Paused && p && !p.Flying &&
            !p.DrivingTank && !p.Sailing && !p.POWWeaponsTaken && !p.transform.parent &&
            ProvinceManager.Instance.ActiveProvince == province;
        if (!Ready() || (center - stand).sqrMagnitude > 35f * 35f)
        {
            Gap(id, "Игрок вне нового командного пункта.");
            yield break;
        }
        var occupied = new List<Vector3> { center };
        foreach (var crate in m.SupplyDumpsNear)
            if (crate && crate.DroppedByPlayer)
            {
                occupied.Add(crate.transform.position);
                Note($"Ящик на стройке, остаток {crate.Supplies}, надпись «{BoardValue(crate.textMeshSuppliesLeft)}».");
            }
        int order = 0;
        foreach (int choice in DeliveryBuildings())
        {
            if (!Ready()) break;
            m.SupplyDumpsNearUpdate();
            if (m.SuppliesNear < m.SupplyCost[choice] || !m.BuildPrefabs[choice])
            {
                Gap(id, $"Недостаточно материалов для постройки {choice}, рядом {m.SuppliesNear}.");
                continue;
            }
            if (!DeliverySite(center, occupied, m.BuildPositions[choice].z, out var feet, out var look))
            {
                Gap(id, "Нет свободного участка около новой базы.");
                break;
            }
            p.transform.position = feet;
            p.transform.rotation = Quaternion.LookRotation(look);
            yield return .45f;
            if (!Ready() || p.Swimming || (feet - p.transform.position).sqrMagnitude > 16f) break;
            int count = m.BuiltObjects.Count;
            foreach (float step in PlaceFacility(choice, id + ".build" + ++order, Ready)) yield return step;
            if (m.BuiltObjects.Count == count) continue;
            occupied.Add(m.BuiltObjects[count].transform.position);
            float start = Time.time, end = Time.realtimeSinceStartup + 15;
            while (Ready() && Time.time - start < 1.6f && Time.realtimeSinceStartup < end) yield return .3f;
        }
        if (!Ready()) { Gap(id, "Стройка прервана. " + DeliveryState()); yield break; }
        p.transform.position = stand;
        p.transform.rotation = rotation;
        yield return 2f;
        Note($"База в {center}, объектов {command.AllBaseBuildings.Count}, склад {(command.StorageWarehouse ? "есть" : "нет")}, " +
             $"вертолётных площадок {command.Helipads.Count}, ремонтных {command.RepairPads.Count}. " +
             $"За цикл очки +{command.ReinforcementPointsGen}, топливо +{command.FuelGen}, расход {command.FuelUse}, темп времени {clock.TimeFactor}.");
        var panel = SupplyObjects<BaseCommandPanel>().FirstOrDefault(b => (b.transform.position - center).sqrMagnitude < 30f * 30f);
        if (!panel) { Gap(id, "Не найдена активная панель новой базы."); yield break; }
        foreach (float t in ReadCommandBoard(panel!, Ready)) yield return t;
        // Request the helicopter first. Do not select another model until the
        // new vehicle actually enters the corresponding player delivery list.
        float deadline = Time.realtimeSinceStartup + 1650;
        foreach (bool air in new[] { true, false })
        {
            if (!Ready() || p.PlayerInTunnel) { Gap(id, "Ожидание прервано. " + DeliveryState()); yield break; }
            foreach (float t in OrderAtBase(air, panel!, stand, origin, Ready, deadline)) yield return t;
        }
    }

    private IEnumerable<float> OrderAtBase(bool air, BaseCommandPanel panel, Vector3 stand, Vector3 origin,
        Func<bool> ready, float deadline)
    {
        string id = "equipment.delivery." + (air ? "heli" : "land");
        var m = BaseCommandManager.Instance;
        var clock = TimeManager.Instance;
        var ui = DeviceUI.Instance;
        var device = SupplyObjects<Device>().Where(d => d.refBaseCommandPanelVehicleSpawn &&
            d.refBaseCommandPanelVehicleSpawn.Helipad == air &&
            (d.transform.position - panel.transform.position).sqrMagnitude < 15 * 15)
            .OrderBy(d => (d.transform.position - panel.transform.position).sqrMagnitude).FirstOrDefault();
        if (!device || !ui || (air ? m.Helipads.Count != 1 || !m.Helipads[0] :
            m.RepairPads.Count != 1 || !m.RepairPadVehicleSpawn))
        {
            Gap(id, "Площадка или кнопка заявки недоступна на новой базе.");
            yield break;
        }

        int selected = air ? m.HeliRequested : m.VehicleRequested;
        var prices = air ? m.HeliPointCosts : Vc ? m.VehiclePointCostsVC : m.VehiclePointCosts;
        var fuels = air ? m.HeliFuelCost : Vc ? m.VehicleFuelCostVC : m.VehicleFuelCost;
        var prefabs = air ? m.HeliPrefabs : Vc ? m.VehiclePrefabsVC : m.VehiclePrefabs;
        if (selected < 0 || selected >= prices.Count || selected >= fuels.Count ||
            selected >= prefabs.Count || selected >= m.VehicleFuelCost.Count ||
            (!air && selected >= m.VehiclePointCosts.Count))
        {
            Gap(id, "Нет модели и цен для выбранной позиции " + selected);
            yield break;
        }
        var expected = air && Vc ? UnitPrefabsVC.Instance.Mi8 : prefabs[selected];
        if (!expected) { Gap(id, "Нет модели выбранной техники."); yield break; }
        // Some versions consult the land price table even for aircraft or VC.
        // Wait for enough stock for either charge. Never grant stocks or points.
        int points = air ? prices[selected] : Math.Max(prices[selected], m.VehiclePointCosts[selected]);
        int fuel = Math.Max(fuels[selected], m.VehicleFuelCost[selected]);
        int Count() => air ? m.HelisSpawned.Count : m.VehiclesSpawned.Count;
        bool Enough() => m.ReinforcementPoints > points && m.FuelStored >= fuel &&
            (air ? m.timeSinceHeliSpawn > 90 : m.timeSinceVehicleSpawn > 60);
        string Stock() => $"{clock.GameHours:D2}:{clock.GameMinutes:D2}, очки {m.ReinforcementPoints}, топливо {m.FuelStored}";
        Note($"{id} — {expected.name} [{selected}], цена {prices[selected]} и {fuels[selected]}, запасы {Stock()}.");
        // Several supply cycles can pass before a request becomes affordable.
        // Wait at the original garrison, then return to the same command board.
        var p = PlayerMotor.Instance;
        bool returnToBase = !Enough() && ready() && ConstructionProvince(origin) == ProvinceManager.Instance.ActiveProvince;
        if (returnToBase)
        {
            p.transform.position = origin;
            Note($"Ожидание у исходного гарнизона {origin}. " + DeliveryState());
            yield return 1f;
            // Use the ladder already tested by the VC patrol. No new entrance
            // is created, and no invulnerability or time adjustment is used.
            if (Vc && ready() && supplyEntrance && (supplyEntrance!.transform.position - origin).sqrMagnitude < 12.25f)
            {
                float stop = Time.realtimeSinceStartup + 5;
                while (ready() && (TunnelManager.Instance.ActiveTunnelEntrance != supplyEntrance ||
                    !TunnelUI.Instance.EnterTunnelHint.activeInHierarchy) && Time.realtimeSinceStartup < stop) yield return .2f;
                if (ready() && TunnelManager.Instance.ActiveTunnelEntrance == supplyEntrance &&
                    TunnelUI.Instance.EnterTunnelHint.activeInHierarchy)
                {
                    TunnelBuild.Instance.EnterTunnel();
                    yield return .5f;
                    Note("Ожидание в тоннеле, спуск по E — " + p.PlayerInTunnel);
                }
            }
        }
        float last = -1;
        while (ready() && !Enough() && Time.realtimeSinceStartup < deadline)
        {
            if (m.ReinforcementPoints != last)
            {
                last = m.ReinforcementPoints;
                Note($"Начисление для {id} — {Stock()}, за цикл +{m.ReinforcementPointsGen} и +{m.FuelGen - m.FuelUse}.");
            }
            if ((m.ReinforcementPoints <= points && m.ReinforcementPointsGen <= 0) ||
                (m.FuelStored < fuel && m.FuelGen <= m.FuelUse) || (fuel > 9 && !m.StorageWarehouse)) break;
            yield return 1f;
        }
        if (returnToBase && ready())
        {
            if (p.PlayerInTunnel && supplyEntrance && TunnelManager.Instance.ActiveTunnelExit == supplyEntrance &&
                TunnelUI.Instance.ExitTunnelHint.activeInHierarchy)
            {
                TunnelBuild.Instance.ExitTunnel();
                yield return .5f;
                Note("Ожидание завершено, выход по E — " + !p.PlayerInTunnel);
            }
            if (p.PlayerInTunnel || !ready())
            {
                Gap(id, "Нельзя вернуться к командному пункту после ожидания. " + DeliveryState());
                yield break;
            }
            p.transform.position = stand;
            yield return 1f;
        }
        if (!ready() || !Enough() || Count() != 0 || !panel || !device ||
            (air ? m.HeliRequested : m.VehicleRequested) != selected)
        {
            Gap(id, "Не удалось дождаться условий заявки на выбранную технику. " + Stock() + ". " + DeliveryState());
            yield break;
        }
        var rotation = p.transform.rotation;
        try
        {
            foreach (float t in AimCommand(device!)) yield return t;
            if (!ready() || !Enough() || !CommandInReach(device!))
            {
                Gap(id, "Не подтверждено наведение на кнопку заказа.");
                yield break;
            }
            WorldPanel(id + ".button", ui.DeviceMainUI);
            float before = m.ReinforcementPoints, tank = m.FuelStored, time = Time.time;
            ui.TurnDeviceOnOff();
            float spent = before - m.ReinforcementPoints, used = tank - m.FuelStored;
            yield return .12f;
            Inspect(id + ".order");
            var messages = ActiveReplies().ToArray();
            Note($"{id} — списано {spent} и {used}, остаток {Stock()}. " + string.Join(" / ", messages));
            if (spent <= 0) { Gap(id, "Заявка не принята."); yield break; }
            if (spent != prices[selected] || used != fuels[selected])
                Gap(id + ".cost", $"Игра списала {spent} очков и {used} ед. топлива при цене {prices[selected]} и {fuels[selected]}.");
            if (!messages.Contains(air ? "Вертолёт в пути…" : "Техника в пути…") ||
                !messages.Contains("Очки подкрепления: −" + spent) ||
                !messages.Any(v => v.StartsWith("Топливо: −")))
                Gap(id + ".message", "Не видны все три уведомления о принятой заявке.");
            float until = Time.realtimeSinceStartup + 150;
            while (ready() && Count() == 0 && Time.time - time < 65 && Time.realtimeSinceStartup < until)
                yield return .25f;
            if (!ready() || Count() != 1 || (air ? !m.HelisSpawned[0] : !m.VehiclesSpawned[0]))
            {
                Gap(id, "Запрошенная техника не зарегистрирована на базе за время ожидания. " + DeliveryState());
                yield break;
            }
            var vehicle = air ? m.HelisSpawned[0].transform : m.VehiclesSpawned[0].transform;
            var pad = air ? m.Helipads[0].transform : m.RepairPadVehicleSpawn.transform;
            float distance = (vehicle.position - pad.position).magnitude;
            yield return .12f;
            Inspect(id + ".arrival");
            Note($"{id} — прибыл {vehicle.name} через {Time.time - time:F1} с, от площадки {distance:F1} м. " +
                string.Join(" / ", ActiveReplies()));
            if (distance > 30f || vehicle.name.Replace("(Clone)", "") != expected.name ||
                (!air && !m.VehiclesSpawned[0].SpawnedByPlayer))
                Gap(id, "Модель, место доставки или признак заказа не совпали с заявкой.");
            if (!ActiveReplies().Contains(air ? "Запрошенный вертолёт прибыл" : "Запрошенная техника прибыла"))
                Gap(id + ".arrival", "Уведомление о прибытии не подтверждено.");
        }
        finally
        {
            if (ready()) { p.transform.position = stand; p.transform.rotation = rotation; }
        }
    }
}
