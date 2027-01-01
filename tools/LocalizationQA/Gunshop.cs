using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class QaStep
{
    // GunshopWeapon is absent from both Vietnam maps in 27441620. The civilian
    // branch exists but is hidden. Keep the whole extra session diagnostic.
    private IEnumerable<float> CheckGunshop()
    {
        Require(!Vc && Env("DATE") != "" && PlayerPrefs.GetInt("GameSavedCSA") == 1 &&
            PlayerPrefs.GetString("CSAveTime") == Env("DATE"), "Нужна исходная тестовая ячейка США.");
        CheckProfile();
        var integration = SteamManager.s_instance;
        bool connected = integration && integration.m_bInitialized;
        try
        {
            if (connected) integration.m_bInitialized = false;
            Require(SupplyOffline() && !SteamManager.Initialized, "Не удалось отключить статистику Steam.");
            foreach (string path in new[]{"BattleRetireButton","YesButton","Canvas/LoyaltySelectMenu/USAButton"})
            {
                ClickRequired(path);
                yield return .35f;
            }
            var corps = GameObject.Find("Canvas/ArmyBranchSelectMenuOn/CorpsSelectMenuUS/CorpTextButtons");
            Button? branch = null;
            for (int i = 0; corps && i < corps.transform.childCount; i++)
            {
                var child = corps.transform.GetChild(i);
                if (child.name == "CivilianButton") branch = child.GetComponent<Button>();
            }
            Require(branch && branch!.interactable, "Нет штатного обработчика гражданской кампании.");
            Note($"Диагностика магазина. CivilianButton видна {branch!.isActiveAndEnabled}. Статистика Steam отключена.");
            branch.onClick.Invoke();
            yield return .35f;
            Require(GameManager.Instance.InUSA, "Не выбрана гражданская кампания.");
            ClickRequired("ConfirmButton");
            yield return .35f;
            ClickRequired("PlayJoinArmyButton");
            float end = Time.realtimeSinceStartup + 270;
            while (!PlayerMotor.Instance || !WeaponManager.Instance || !QuickTextUI.Instance ||
                   !AmericaManager.Instance || LoadingTextMainScene.Instance?.LoadingText?.isActiveAndEnabled == true)
            {
                Require(Time.realtimeSinceStartup < end, "Не загрузилась карта США.");
                yield return .3f;
            }
            yield return 2f;
            CheckProfile();
            Require(GameManager.Instance.Faction == 1 && GameManager.Instance.InUSA && !GameManager.Instance.InHawaii &&
                SupplyOffline() && !SteamManager.Initialized, "Неверная сторона, карта или подключение Steam.");
            Inspect("gunshop.start", true);
            PreviewCarPrice();
            foreach (float t in ShopPurchase()) yield return t;
        }
        finally
        {
            if (connected && integration) integration.m_bInitialized = true;
        }
        Require(PlayerPrefs.GetInt("GameSavedCSA") == 1 && PlayerPrefs.GetString("CSAveTime") == Env("DATE"),
            "После проверки магазина изменилась тестовая ячейка.");
    }

    private IEnumerable<float> ShopPurchase()
    {
        var p = PlayerMotor.Instance;
        var w = WeaponManager.Instance;
        var ui = WeaponSupplyUI.Instance;
        var wallet = CareerManager.Instance;
        bool Ready() => SupplyOffline() && p && w && ui && wallet && !GameManager.Instance.Paused &&
            !PlayerStats.Instance.PlayerIsDead && !p.Flying && !p.Sailing && !p.DrivingTank && !p.POWWeaponsTaken;
        if (!Ready()) { Gap("gunshop.start", "Игроку недоступен обмен оружия."); yield break; }
        var start = p.transform.position;
        IEnumerable<WeaponSupply> Offers() => SupplyObjects<WeaponSupply>().Where(x => x.GunshopWeapon && x.MainWeapon &&
            !x.AmmoSupply && !x.DroppedWeapon && x.WeaponId > 0 && x.WeaponId < w.MainWeaponNames.Count &&
            x.WeaponId != w.MainWeapon && (x.Faction == 0 || x.Faction == 1) &&
            (GameManager.Instance.CareerMode ? x.RankRequiredCareerMode : x.RankRequired) <= RankManager.Instance.PlayerRank)
            .OrderBy(x => x.GunshopPrice).ThenBy(x => (x.transform.position - start).sqrMagnitude).Take(12);
        bool AtCounter(WeaponSupply x)
        {
            if (!x || !x.isActiveAndEnabled || !Ready()) return false;
            x.CheckPlayerNear();
            return w.WeaponSupplyActive == x && ui.WeaponSupplyDisplayUI.activeInHierarchy &&
                !w.ReloadingMain && !w.ReloadingSecondary && !(ItemUI.Instance && ItemUI.Instance.ItemSearchUI.activeSelf) &&
                !(DeviceUI.Instance && DeviceUI.Instance.DeviceMainUI.activeSelf);
        }
        // Check a refusal while the original balance is still intact.
        var expensive = Offers().FirstOrDefault(x => x.GunshopPrice > wallet.Dollars);
        if (expensive)
        {
            p.transform.position = expensive!.transform.position + Vector3.up * .12f;
            yield return 0;
            yield return 0;
            if (AtCounter(expensive))
            {
                int old = w.MainWeapon;
                float money = wallet.Dollars;
                w.WeaponPickup();
                Inspect("gunshop.declined", true);
                Require(w.MainWeapon == old && wallet.Dollars == money, "Изменился инвентарь при отказе магазина.");
                Note($"Отказ при балансе {money}, сообщение «{QuickTextUI.Instance.QuickTextColorDisplay.text}».");
            }
        }
        // Wait for a real pickup trigger. Do not select bank vaults or change the balance.
        static bool OutsideVault(DollarBills cash)
        {
            for (var t = cash.transform; t; t = t.parent)
                if (t.name.Contains("Vault") || t.name.Contains("Bank")) return false;
            return !cash.BankMoneyOrGold;
        }
        var finds = SupplyObjects<DollarBills>().Where(x => (x.GoldNuggetSmall || x.GoldNuggetMed || x.DollarPile)
            && OutsideVault(x)).OrderByDescending(x => x.GoldNuggetMed).ThenByDescending(x => x.GoldNuggetSmall)
            .ThenBy(x => (x.transform.position-start).sqrMagnitude).Take(6).ToArray();
        Note($"Магазин, оружие {w.MainWeapon}, наличные {wallet.Dollars}, доступных находок (до шести) {finds.Length}.");
        foreach (var x in finds)
        {
            if (!Ready() || wallet.Dollars > 275) break;
            if (!x || !x.isActiveAndEnabled) continue;
            float before = wallet.Dollars;
            string name = x.name;
            p.transform.position = x.transform.position;
            yield return .5f;
            Note($"Находка {name}, деньги {before} → {wallet.Dollars}.");
        }
        for (int pass = 1; pass <= 2 && Ready(); pass++)
        {
            string id = pass == 1 ? "gunshop.purchase" : "gunshop.exchange";
            bool bought = false;
            foreach (var x in Offers().Where(x => x.GunshopPrice < wallet.Dollars).ToArray())
            {
                if (!Ready() || !x || !x.isActiveAndEnabled) continue;
                p.transform.position = x.transform.position + Vector3.up * .12f;
                yield return 0;
                yield return 0;
                float end = Time.realtimeSinceStartup + 6;
                while (QuickTextUI.Instance.QuickTextDisplayUI.activeSelf && Time.realtimeSinceStartup < end) yield return .1f;
                if (!AtCounter(x)) continue;
                int old = w.MainWeapon, model = x.WeaponId, price = x.GunshopPrice;
                float before = wallet.Dollars;
                Note($"Предложение {x.name}, цена {price}, показано «{ui.WeaponToPickupName.text}» и «{ui.WeaponToDropName.text}».");
                Inspect(id + ".offer", true);
                Require(ui.WeaponToPickupName.text.EndsWith($" за {price} $") && ui.WeaponToDropName.text.StartsWith("Продать"),
                    "Не переведена цена покупки или продажи.");
                w.WeaponPickup();
                Inspect(id + ".result", true);
                float credit = wallet.Dollars - before + price;
                Note($"Покупка G, оружие {old} → {w.MainWeapon}, деньги {before} → {wallet.Dollars}, зачтено за обмен {credit}.");
                if (w.MainWeapon != model || (old == 0 && credit != 0) || wallet.Dollars == before)
                    Gap(id, "Нет подтверждения смены модели и расчёта за покупку.");
                else bought = true;
                if (old != 0 && !ui.WeaponToDropName.text.EndsWith($" за {credit} $"))
                    Gap(id, "Сумма за прежнее оружие не совпадает с ценой на витрине.");
                break;
            }
            if (!bought) { Gap(id, "Нет подтверждённой покупки, проверить баланс и наличие витрины."); yield break; }
            yield return .25f;
        }
    }
}
