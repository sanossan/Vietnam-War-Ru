using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

public sealed partial class QaStep
{
    // The interop assembly only exposes the Renderer.enabled setter.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte RendererState(IntPtr renderer);

    private static RendererState? GetRendererState()
    {
        var address = IL2CPP.il2cpp_resolve_icall("UnityEngine.Renderer::get_enabled()");
        return address == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<RendererState>(address);
    }

    private static Transform? VillageFlags(Transform village)
    {
        // The unused flag container on the village itself is inactive.
        for (int i = 0; i < village.childCount; i++)
        {
            var group = village.GetChild(i);
            if (!group.name.StartsWith("Stronghold", StringComparison.Ordinal)) continue;
            for (int j = 0; j < group.childCount; j++)
            {
                var child = group.GetChild(j);
                if (child.name == "MapIconFlags" && child.gameObject.activeInHierarchy) return child;
            }
        }
        return null;
    }

    // Map labels are TextMesh objects outside the HUD canvas, including landmarks
    // whose GameObject names are unique. Preserve world coordinates separately.
    private void ReadPlaceNames(string phase)
    {
        var camera = CameraManager.Instance.CameraMap;
        var enabled = GetRendererState();
        Note($"Карта {phase}: масштаб {camera.orthographicSize}, положение {camera.transform.position}, маска {camera.cullingMask}.");
        int count = 0;
        foreach (var obj in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<TextMesh>(), false))
        {
            var label = obj.TryCast<TextMesh>();
            if (!label || !label!.gameObject.activeInHierarchy) continue;
            var path = label.name;
            for (var p = label.transform.parent; p; p = p.parent) path = p.name + "/" + path;
            if (!path.StartsWith("Map/", StringComparison.Ordinal) &&
                label.name is not ("MapSensorText" or "VillageName" or "BaseName")) continue;
            var renderer = label.GetComponent<MeshRenderer>();
            if (!renderer || MeshBounds == null) continue;
            var value = BoardValue(label);
            if (!value.Any(char.IsLetter)) continue;
            if (label.name == "MapSensorText")
                Require(value == "Датчик", $"Не переведена метка {path} — {value}");
            if (label.name == "BaseName")
                Require(value != "LZ" && !value.StartsWith("LZ ", StringComparison.Ordinal),
                    $"Не переведена площадка высадки: {path} — {value}");
            // Many POIs use spaced capitals which the inventory classifies
            // as symbols. A word-by-word Latin check would miss these.
            if (path.StartsWith("Map/", StringComparison.Ordinal))
                Require(value.Any(c => c is >= 'А' and <= 'я' or 'Ё' or 'ё') || value == "COSVN",
                    $"Нет перевода на карте: {path} — {value}");
            MeshBounds(renderer.Pointer, out var b);
            var c = b.center;
            var e = b.extents;
            var t = label.transform;
            var pos = t.position;
            var local = t.localPosition;
            var rot = t.rotation;
            var scale = t.lossyScale;
            Emit(new {type="note", message="Карта", phase, path, value,
                layer=label.gameObject.layer, enabled=enabled?.Invoke(renderer.Pointer),
                children=t.childCount, components=label.GetComponents<Component>().Length,
                position=new[]{pos.x,pos.y,pos.z}, localPosition=new[]{local.x,local.y,local.z},
                rotation=new[]{rot.x,rot.y,rot.z,rot.w}, lossyScale=new[]{scale.x,scale.y,scale.z},
                center=new[]{c.x,c.y,c.z}, extents=new[]{e.x,e.y,e.z}});
            if (label.name is "VillageName" or "BaseName" && t.parent)
            {
                var flags = label.name == "VillageName" ? VillageFlags(t.parent) : t.parent;
                for (int i = 0; flags && i < flags!.childCount; i++)
                {
                    var flag = flags.GetChild(i);
                    if (!flag.name.Contains("Flag", StringComparison.Ordinal) || !flag.gameObject.activeInHierarchy) continue;
                    var mesh = flag.GetComponent<MeshRenderer>();
                    if (!mesh || enabled?.Invoke(mesh.Pointer) == 0) continue;
                    MeshBounds(mesh.Pointer, out var bounds);
                    var center = bounds.center;
                    var half = bounds.extents;
                    var q = flag.rotation;
                    Emit(new {type="note", message="Флаг", phase, path, value, flag=flag.name,
                        rotation=new[]{q.x,q.y,q.z,q.w}, layer=flag.gameObject.layer, center=new[]{center.x,center.y,center.z},
                        extents=new[]{half.x,half.y,half.z}});
                }
            }
            count++;
        }
        Note($"Активные надписи TextMesh при открытой карте — {count}.");
        if (count == 0) Gap("world.names", "При открытой карте не найдено ни одной подписи.");
    }

    private void PreviewCampaignMessages()
    {
        var q = QuickTextUI.Instance;
        var ranks = RankManager.Instance.RankTitlesArmy;
        for (int i = 0; i < ranks.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(ranks[i])) continue;
            Preview("world.promotion." + i, q.QuickHeadlineTextDisplayUI, (q.QuickHeadlineTextDisplay, ranks[i]));
        }
        var rations = RationSubMenuUI.Instance;
        if (rations)
            foreach (var meat in rations.MeatRawNames)
                if (!string.IsNullOrWhiteSpace(meat))
                    Preview("world.meat." + meat, q.QuickTextColorDisplayUI, (q.QuickTextColorDisplay, meat + " picked up"));
        foreach (var region in new[] {"Cambodia", "Central Highlands", "DMZ Region", "Laos", "Mekong Region", "Saigon Region"})
        {
            Preview("world.capture." + region.Replace(" ", ""), q.QuickHeadlineTextDisplayUI,
                (q.QuickHeadlineTextDisplay, region + " Victory Point Captured! 4/10"));
            Preview("world.allPoints." + region.Replace(" ", ""), q.QuickHeadlineTextDisplayUI,
                (q.QuickHeadlineTextDisplay, "All " + region + " Victory Points Captured!"));
        }
        Preview("world.border", q.QuickTextColorDisplayUI, (q.QuickTextColorDisplay, "Entering Unauthorized Area!"));
        Preview("world.provinceOutside", q.QuickTextColorDisplayUI, (q.QuickTextColorDisplay, "Not in S. Vietnam"));
        // A trailing CR in the soldier's name was observed in a live VC notification.
        Preview("world.soldier.return", q.QuickTextColorDisplayUI, (q.QuickTextColorDisplay, "Hoc\r is back from hospital!"));
        Preview("world.soldier.radio", q.QuickTextColorDisplayUI, (q.QuickTextColorDisplay, "Hoc\r too far away"));
        Preview("world.soldier.dead", q.QuickTextColorDisplayUI, (q.QuickTextColorDisplay, "Hoc\r is dead"));
        Preview("world.soldier.hospital", q.QuickTextDisplayUI, (q.QuickTextDisplay, "Hoc\r hospitalized"));
        Preview("world.soldier.extracted", q.QuickTextDisplayUI, (q.QuickTextDisplay, "Body of Hoc\r extracted"));
        Preview("world.soldier.found", q.QuickTextDisplayUI, (q.QuickTextDisplay, "Body of Hoc\r found!"));
        if (Vc && OperationsManagerVC.Instance)
        {
            foreach (var op in OperationsManagerVC.Instance.Operations)
                if (op && op.OperationName.StartsWith("Operation ", StringComparison.Ordinal))
                    Preview("world.operation." + op.name, q.QuickTextColorDisplayUI,
                        (q.QuickTextColorDisplay, "Operation " + op.OperationName));
        }
        var skill = SkillsUI.Instance.SkillGainLine1;
        Preview("world.skill", skill.gameObject, (skill, "Faith +10"));
        foreach (var item in new[] {"M14 Rifle", "M2A1-7 Flamethrower", "M79 Grenade Launcher",
            "M2 Mortar", "Bamboo Spear", "Paddy Knife", "SKS", "Owens", "PTRD", "RPDm"})
            Preview("world.weapon." + item, skill.gameObject, (skill, item + "+"));
        Preview("world.dog.skill", skill.gameObject, (skill, "Dog: Intelli.+"));
        var panels = new[] {q.QuickTextDisplayUI, q.QuickTextLine2DisplayUI, q.QuickTextLine3DisplayUI,
            q.QuickTextLine4DisplayUI, q.QuickTextLine5DisplayUI};
        var labels = new[] {q.QuickTextDisplay, q.QuickTextLine2Display, q.QuickTextLine3Display,
            q.QuickTextLine4Display, q.QuickTextLine5Display};
        var saved = labels.Select(t => t.text).ToArray();
        var active = panels.Select(p => p.activeSelf).ToArray();
        var messages = new[]
        {
            "Khe Sanh Combat Base is under siege!", "FSB Alpine is under siege!",
            "FSB Alpine has been retaken by the Enemy!", "FSB Alpine is under attack!", " Contested!",
            " has been retaken by the Enemy!", " has fallen!", " is under attack!", " is under siege!", " retaken by the Enemy!",
            " taken by enemy!", " taken by the Enemy!", " taken by USA!", " taken by Vietcong!", " not equipped",
            "Laundry picked up", "Aircraft +5HP", "Soviet adv. Kill 10XP", "Rocketstrap lvl 10 reached",
            "Rocketstrap skill lvl 10 required", "4 Ruderalis seeds planted", "4 North Star seeds planted",
            "4 Texicana seeds planted", "4 Junglestick seeds planted", "4 Haze seeds planted",
            "4 Indicaaa seeds planted", "-15$", "Rainy Season begins...", "Rainy Season ended.", "Enemy Soldier Killed!",
            "Dog Loyalty: 9%", "10 Loyalty needed", "You fed your dog some meat", "No meat. Dog fed 1 Ration", "Dog not hungry yet",
            "You gave a Janky Bar", "Village Loyalty +4", "You gave a Ration", "You gave 10$", "You gave your dog a treat",
            "You deposited: 125$", "Account Ballance: 200$", "You Withdrew: 50$", "Not enough money for repairs", "No Police Nearby",
            "+0,0 Rice added to nearest base", "+0.0 Rice added to nearest base",
            "+0,1 Rice added to nearest base", "+0.3 Rice added to nearest base", "No Rice available"
        };
        try
        {
            for (int i = 0; i < messages.Length; i += labels.Length)
            {
                for (int j = 0; j < labels.Length; j++)
                {
                    panels[j].SetActive(i + j < messages.Length);
                    if (i + j >= messages.Length) continue;
                    labels[j].text = messages[i + j];
                    var value = labels[j].text;
                    if (messages[i + j] is "+0,0 Rice added to nearest base" or "+0.0 Rice added to nearest base")
                        Require(value.Contains("менее 0,05"), "Положительный сбор риса отображается как нулевой.");
                    Require(!string.IsNullOrWhiteSpace(value) && !value.Any(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z') &&
                        (messages[i + j] != "-15$" || value == "−15 $"), $"Пропуск в уведомлении {messages[i + j]} → {value}");
                }
                Inspect("world.notifications." + i, true);
            }
        }
        finally
        {
            for (int j = 0; j < labels.Length; j++)
            {
                labels[j].text = saved[j];
                panels[j].SetActive(active[j]);
            }
        }
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> CheckLocalReplies()
    {
        var manager = SoldierManager.Instance;
        if (!manager || !ChatBot.Instance) yield break;
        if (manager.SoldiersNear.Count == 0)
        {
            var player = PlayerMotor.Instance;
            var ally = SupplyObjects<SoldierMotor>().Where(s => s != player.RefSoldierMotor &&
                !s.Civilian && !s.Dead && s.FromSoldierAI && s.FromSoldierAI.Faction == (Vc ? 2 : 1))
                .OrderBy(s => (s.transform.position - player.transform.position).sqrMagnitude).FirstOrDefault();
            if (ally)
            {
                player.transform.position = ally!.transform.position + Vector3.right * 2f;
                yield return .7f;
            }
        }
        int replies = 0;
        foreach (var question in new[] {"xp", "bodycount", "hp"})
        {
            if (manager.SoldiersNear.Count == 0) break;
            ChatBot.Instance.ChatInput(question);
            yield return .2f;
            foreach (var soldier in manager.SoldiersNear)
            {
                if (!soldier) continue;
                var ai = soldier.GetComponent<SoldierAI>();
                if (!ai || !ai.ChatAnswering || !ai.DisplayText || !ai.DisplayText.activeInHierarchy) continue;
                var reply = BoardValue(ai.DisplayText.GetComponent<TextMesh>());
                if (string.IsNullOrWhiteSpace(reply)) continue;
                Note($"Ответ через ChatInput «{question}» — «{reply}».");
                replies++;
            }
            yield return 2.5f;
        }
        if (replies == 0) Gap("world.chat", "Бойцы рядом не ответили на вопросы.");
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> CheckSpecialItems()
    {
        var p = PlayerMotor.Instance;
        var origin = p.transform.position;
        var offers = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Device>(), true)
            .Select(o => o.Cast<Device>()).Where(d => d && d.refSpecialItemShop &&
                (d.refSpecialItemShop.JungleBoots || d.refSpecialItemShop.PlayboobMagazine))
            .OrderBy(x => (x.transform.position - origin).sqrMagnitude)
            .GroupBy(x => x.refSpecialItemShop.JungleBoots).Select(g => g.First()).ToArray();
        int reached = 0;
        foreach (var d in offers)
        {
            // Buying the magazine, equipping it and trying to buy it again
            // can occupy all five message slots before we reach the boots.
            for (int wait = 0; wait < 12 && ActiveReplies().Any(); wait++) yield return .25f;
            if (!d || PlayerStats.Instance.PlayerIsDead) break;
            p.transform.position = d.transform.position + Vector3.right;
            yield return 1f;
            for (int i = 0; i < 12 && d && !d.isActiveAndEnabled; i++) yield return .5f;
            if (!d || !d.isActiveAndEnabled || PlayerStats.Instance.PlayerIsDead) continue;
            foreach (float t in AimCommand(d)) yield return t;
            if (!CommandInReach(d)) continue;
            reached++;
            var item = d.refSpecialItemShop;
            var career = CareerManager.Instance;
            var name = item.JungleBoots ? "boots" : "magazine";
            var id = item.JungleBoots ? 64 : 59;
            Inspect("world.item." + name);
            for (int i = 0; i < (Vc || item.JungleBoots ? 1 : 2) && CommandInReach(d); i++)
            {
                var cash = career.Dollars;
                bool owned = SpecialItemManager.Instance.SpecialItemsFound.Contains(id);
                string response = Vc ? "Вы не можете это купить" :
                    cash < item.price ? "Не хватает наличных" : owned ? "У вас это уже есть" : "Особый предмет куплен";
                bool buy = !Vc && !owned && cash >= item.price;
                DeviceUI.Instance.TurnDeviceOnOff();
                yield return .15f;
                Inspect($"world.item.{name}.{i}");
                bool found = SpecialItemManager.Instance.SpecialItemsFound.Contains(id);
                Note($"Особый предмет {name}, цена {item.price}, наличные {cash} → {career.Dollars}, в инвентаре {found}.");
                if (found != (owned || buy) || cash - career.Dollars != (buy ? item.price : 0))
                    Gap("world.item." + name, "Стоимость или выдача предмета расходится с условиями покупки.");
                if (!ActiveReplies().Contains(response))
                    Gap("world.item." + name, $"Не видно ответа «{response}».");
            }
        }
        if (reached < 2) Gap("world.items", $"Доступны витрины: {reached} из 2. Проверить ботинки и журнал.");
    }

    [HideFromIl2Cpp]
    private IEnumerable<float> VisitVillage()
    {
        var player = PlayerMotor.Instance;
        if (!player || player.Seated || PlayerStats.Instance.PlayerIsDead || GameManager.Instance.Paused)
        {
            Gap("world.village", "Для разговора нужен живой персонаж вне техники.");
            yield break;
        }
        var start = player.transform.position;
        foreach (float t in CheckLocalReplies()) yield return t;
        var ui = ShopkeeperUI.Instance;
        var career = CareerManager.Instance;
        var shops = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<ShopVietnam>(), true)
            .Select(o => o.Cast<ShopVietnam>()).Where(s => s && s.RefShopkeeper && s.Price > 0)
            .OrderByDescending(s => s.isActiveAndEnabled)
            .ThenBy(s => (s.transform.position - start).sqrMagnitude).ToArray();
        foreach (var s in shops.GroupBy(x => x.ShopType).Select(g => g.First()))
            Note($"Лавка {s.ShopType} — «{s.ProductOrServiceName}», цена {s.Price}, активна {s.isActiveAndEnabled}.");
        Note($"Лавок {shops.Length}, наличные {career.Dollars}.");
        try
        {
            int purchases = 0;
            foreach (var shop in shops.Where(s => s.Price <= 10 && s.ShopType is 1 or 3 or 5 or 7 or 8 or 14 or 15 or 16 or 17)
                .GroupBy(s => s.ShopType).Select(g => g.First()).Take(5))
            {
                if (!shop) continue;
                if (PlayerStats.Instance.PlayerIsDead) break;
                player.transform.position = shop.transform.position + Vector3.up;
                for (int attempt = 0; attempt < 15; attempt++)
                {
                    yield return .7f;
                    if (!shop || !shop.RefShopkeeper || PlayerStats.Instance.PlayerIsDead) break;
                    if (ui.activeShopVietnam == shop && ui.ShopkeeperMainUI.activeInHierarchy) break;
                    var vendor = shop.RefShopkeeper.shopKeeper;
                    if (!vendor && attempt is 4 or 10)
                        vendor = SupplyObjects<Shopkeeper>().FirstOrDefault(s => s.RefShopVietnam == shop && s.shopKeeper)?.shopKeeper;
                    if (vendor) player.transform.position = vendor!.transform.position + Vector3.right * .8f;
                }
                if (!shop || PlayerStats.Instance.PlayerIsDead || ui.activeShopVietnam != shop ||
                    !ui.ShopkeeperMainUI.activeInHierarchy)
                {
                    if (shop) Note($"Лавка {shop.ShopType} не открылась, покупка не проверена.");
                    continue;
                }
                Inspect("world.shop." + shop.ShopType);
                var cash = career.Dollars;
                var price = shop.Price;
                Note($"Предложение «{ui.ShopkeeperText.text}», до покупки {cash}, цена {price}.");
                ui.PlayerBuyAttempt();
                yield return .25f;
                Inspect("world.purchase." + shop.ShopType);
                Note($"После покупки {career.Dollars}, разница {cash - career.Dollars}.");
                if (cash - career.Dollars == price) purchases++;
                else Gap("world.price", $"Цена {price}, фактически списано {cash - career.Dollars}.");
                // Leaving the seller's activation area in one jump bypasses
                // the proximity callback that closes the price prompt.
                // Neighbouring vendors can open a different offer during the walk.
                for (int trial = 0; trial < 2 && ui.ShopkeeperMainUI.activeInHierarchy; trial++)
                {
                    var current = ui.activeShopVietnam;
                    if (!current) break;
                    // Some stalls have several keepers. The reverse link on the
                    // stall may refer to a different, inactive keeper.
                    var seller = SupplyObjects<Shopkeeper>().Where(s => s.RefShopVietnam == current && s.shopKeeper)
                        .OrderBy(s => (s.shopKeeper.transform.position - player.transform.position).sqrMagnitude)
                        .FirstOrDefault();
                    var pos = seller ? seller!.shopKeeper.transform.position : player.transform.position;
                    player.transform.position = pos + (trial == 0 ? Vector3.right * 8f : Vector3.back * 14f);
                    // The distant-seller timer can take eight game seconds.
                    for (int i = 0; i < 18 && ui.activeShopVietnam == current && ui.ShopkeeperMainUI.activeInHierarchy; i++)
                        yield return .5f;
                    if (ui.activeShopVietnam == current && seller && seller!.isActiveAndEnabled && seller.shopKeeper &&
                        (seller.shopKeeper.transform.position - player.transform.position).sqrMagnitude > 12.25f)
                        seller.CheckPlayerNear();
                }
                if (ui.ShopkeeperMainUI.activeInHierarchy)
                {
                    Gap("world.shop.exit", $"После отхода осталась цена «{ui.ShopkeeperText.text}», та же лавка: {ui.activeShopVietnam == shop}.");
                    break;
                }
                if (purchases >= 3) break;
            }
            if (purchases == 0) Gap("world.purchase", "Не удалось оплатить товар у открытой лавки.");
            if (PlayerStats.Instance.PlayerIsDead)
            {
                Gap("world.villager", "Персонаж погиб до разговора с жителями.");
                yield break;
            }
            // Travelling to a seller can unload the villages near the original spawn.
            var towns = SupplyObjects<VillageControl>().Where(v => v.Population > 0)
                .OrderBy(v => (v.transform.position - player.transform.position).sqrMagnitude).ToArray();
            int contacts = 0;
            foreach (var village in towns.Take(3))
            {
                if (!village) continue;
                if (PlayerStats.Instance.PlayerIsDead) break;
                player.transform.position = village.transform.position + Vector3.up;
                yield return 4f;
                Note($"Деревня {village.Name}, провинция {ProvinceManager.Instance.ActiveProvince}, жителей {village.Population}.");
                foreach (float t in ObjectivesPages(true)) yield return t;
                var people = SupplyObjects<SoldierMotor>().Where(s => s.Civilian && !s.Dead && !s.ShopKeeper &&
                    s.FromSoldierAI && s.HomeBuilding && s.Village == village)
                    .OrderBy(s => (s.transform.position - player.transform.position).sqrMagnitude).Take(4).ToArray();
                var passport = PassportUI.Instace;
                foreach (var person in people)
                {
                    if (!person || person.Dead || PlayerStats.Instance.PlayerIsDead) continue;
                    player.transform.position = person.transform.position + Vector3.right;
                    person.SoldierTouched();
                    var panel = Vc ? passport.InteractionVC_MainUI : passport.InteractionUS_MainUI;
                    if (!panel.activeInHierarchy || CivilianManager.Instance.ActiveCitizenMain != person) continue;
                    Inspect("world.villager");
                    contacts++;
                    if (Vc && BaseManagerVC.Instance && BaseManagerVC.Instance.FindBaseNearestPlayer() &&
                        MissionControlManager.Instance && MissionControlManager.Instance.CurrentMissionType != 24)
                    {
                        var rice = person.FromSoldierAI.Rice;
                        passport.RiceTax();
                        Note($"Рис у жителя: {rice} → {person.FromSoldierAI.Rice}.");
                        Inspect("world.rice");
                        if (rice > 0 && person.FromSoldierAI.Rice == 0)
                        {
                            passport.RiceTax();
                            Inspect("world.rice.empty");
                        }
                    }
                    var headline = QuickTextUI.Instance.QuickHeadlineTextDisplay.rectTransform;
                    var position = headline.anchoredPosition;
                    var scale = headline.localScale;
                    if (Vc) passport.RecruitCivilian();
                    else passport.PassportCheck();
                    yield return .2f;
                    Inspect(Vc ? "world.recruit" : "world.papers");
                    if (!Vc && passport.PassportOpenUI.activeInHierarchy)
                    {
                        CheckPassportHeadline();
                        passport.PassportCheck();
                    }
                    yield return .6f;
                    if (!Vc && !passport.PassportOpenUI.activeInHierarchy)
                        Require(headline.anchoredPosition == position && headline.localScale == scale,
                            "После закрытия паспорта не восстановилось положение уведомления.");
                    if (contacts >= 2) break;
                }
                if (contacts >= 2) break;
            }
            if (contacts == 0) Gap("world.villager", "Жители недоступны для разговора.");
            Note($"Покупок с оплатой {purchases}, разговоров {contacts}.");
            if (!PlayerStats.Instance.PlayerIsDead)
                foreach (float t in CheckSpecialItems()) yield return t;
        }
        finally
        {
            if (player && !PlayerStats.Instance.PlayerIsDead) player.transform.position = start;
        }
    }

    private void CheckPassportHeadline()
    {
        var q = QuickTextUI.Instance;
        var panel = q.QuickHeadlineTextDisplayUI;
        var label = q.QuickHeadlineTextDisplay;
        bool active = panel.activeSelf;
        string saved = label.text;
        try
        {
            panel.SetActive(true);
            label.text = "Thiên Ngôn taken by USA!";
            Inspect("world.papers.headline", true);
            var box = Box(label);
            Require(label.text == "Тхьеннгон под контролем США!" && box != null &&
                box[0] > 600 && box[2] < 1320 && box[1] > 900 && box[3] < 980,
                "Уведомление о захвате деревни не помещается над паспортом.");
        }
        finally
        {
            label.text = saved;
            panel.SetActive(active);
        }
    }
}
