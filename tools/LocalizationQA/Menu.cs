using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public sealed partial class QaStep
{
    private IEnumerable<float> Menu()
    {
        if (Want("menu"))
        {
            Inspect("menu.main");
            foreach (var wait in MenuSettings()) yield return wait;
            yield return 0.1f;
            foreach (var wait in SelectSide()) yield return wait;
            Inspect("menu.return");
        }

        if (Want("slots"))
            foreach (var wait in MenuSlots()) yield return wait;

        if (!Want("career")) yield break;
        ClickRequired("BattleRetireButton");
        yield return 0.1f;
        Require(GameObject.Find(Vc ? "RetireWarningVC" : "RetireWarningUS"), "Нет подтверждения для выбранной стороны");
        Inspect("career.warning");
        ClickRequired("NoButton");
        yield return 0.1f;
        Require(StartMenuControl.Instance.MainMenu.activeInHierarchy, "Не сработала отмена новой карьеры");
        Inspect("career.cancel");

        // Update 63 has no back button on the final setup screen. Reload just
        // this scene between the two independent base lists and before play.
        foreach (var wait in MenuCareer(false)) yield return wait;
        if (!Vc)
            foreach (var wait in MenuCareer(true)) yield return wait;
    }

    private IEnumerable<float> MenuSettings()
    {
        var start = StartMenuControl.Instance;
        var menu = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<StartMenuControlVietnam>(), false)
            .Select(o => o.TryCast<StartMenuControlVietnam>()).First(m => m)!;
        start.SettingsButtonClick();
        yield return 0.1f;
        Require(start.SettingsMenu.activeInHierarchy, "Настройки не открылись");
        Inspect("menu.settings");
        start.GameSettingsButtonClick();
        yield return 0.1f;
        Require(start.GameSettingsMenu.activeInHierarchy, "Не открылась первая страница общих настроек");
        Inspect("menu.general");
        MenuExamples("menu.generalValues",
            (menu.AnimalsDisplay, new[] { "None", "Many", "Normal", "No animals" }),
            (menu.AutoSaveDisplay, new[] { "Off", "5 mins", "10 mins", "20 mins", "30 mins", "60 mins" }));
        menu.ChangePageSettingsGeneral();
        yield return 0.1f;
        Require(menu.GeneralSettingsMenuPage2.activeInHierarchy, "Не открылась вторая страница общих настроек");
        Inspect("menu.general2");
        MenuCycle("menu.vehicles", menu.LandVehiclesDisplay, "LandVehiclesSettingLevelUp", 3);
        MenuCycle("menu.dismemberment", menu.DismembExpl, "DismembExplLevelUp", 2);
        MenuExamples("menu.general2Values",
            (menu.DayNightCycleText, new[] { "12 minutes", "18 minutes", "24 minutes", "30 minutes",
                "1 hour", "4 hours", "12 hours", "24 hours" }),
            (menu.ArtilleryReduced, new[] { "Normal", "Reduced" }),
            (menu.PreLoadRegions, new[] { "No", "S. Vietnam", "All" }),
            (menu.StartTimeOfDayDisplay, new[] { "Morning", "Evening" }),
            (menu.MissionMarkerText, new[] { "Map only", "Map + 3D" }));
        menu.ChangePageSettingsGeneral();
        start.SettingsSubBackButtonClick();
        start.PerformanceSettingsButtonClick();
        yield return 0.1f;
        Require(start.PerformanceSettingsMenu.activeInHierarchy, "Не открылась первая страница графики");
        Inspect("menu.graphics");
        MenuCycle("menu.fps", menu.FrameRateDisplay, "FrameRateLevelUp", 7);
        MenuQuality("menu.quality", start.QualityLevelDisplay);
        MenuExamples("menu.graphicsValues",
            (menu.FullScreenDisplay, new[] { "No", "Borderless", "Yes(Borders)" }),
            (menu.FrameRateDisplay, new[] { "Unlocked (60)", "Unlocked (144)", "Unlocked (360)" }),
            (start.QualityLevelDisplay, new[] { "Highest" }));
        menu.ChangePageSettingsGraphics();
        yield return 0.1f;
        Require(menu.GraphicsSettingsMenuPage2.activeInHierarchy, "Не открылась вторая страница графики");
        Inspect("menu.graphics2");
        menu.ChangePageSettingsGraphics();
        start.SettingsSubBackButtonClick();
        start.AudioSettingsButtonClick();
        yield return 0.1f;
        Require(start.AudioSettingsMenu.activeInHierarchy, "Не открылись настройки звука");
        Inspect("menu.audio");
        start.SettingsSubBackButtonClick();
        start.ControlSettingsButtonClick();
        yield return 0.1f;
        Require(start.ControlsSettingsMenu.activeInHierarchy, "Не открылись настройки управления");
        Inspect("menu.controls");
        MenuExamples("menu.controlsValues",
            (menu.InvertFlightControlYDisplay, new[] { "Normal", "Inverted" }),
            (menu.InvertInfantryControlYDisplay, new[] { "Normal", "Inverted" }),
            (menu.YawRollInvertedControlDisplay, new[] { "Yes", "No" }));
        start.SettingsSubBackButtonClick();
        start.GameSettingsButtonClick();
        yield return 0.1f;
        Require(start.GameSettingsMenu.activeInHierarchy, "Не удалось повторно открыть общие настройки");
        Inspect("menu.reopen");
        start.SettingsSubBackButtonClick();
        start.SettingsBackButtonClick();
    }

    private void MenuCycle(string id, Text label, string button, int count)
    {
        string original = label.text;
        var values = new HashSet<string>();
        for (int i = 0; i < count; i++)
        {
            ClickRequired(button);
            values.Add(label.text);
            Inspect(id + i);
        }
        Require(label.text == original && values.Count == count, "Неполный цикл значений " + id);
    }

    private void MenuQuality(string id, Text label)
    {
        int initial = QualitySettings.GetQualityLevel();
        var values = new HashSet<string>();
        // Use the visible arrows. The sixth label, Highest, is a separate
        // diagnostic sample because the game hides the up arrow at five.
        for (int target = 1; target <= 5; target++)
        {
            MenuSetQuality(target);
            values.Add(label.text);
            Inspect(id + target);
        }
        MenuSetQuality(initial);
        Require(values.Count == 5, "Не все уровни графики различимы в " + id);
    }

    private void MenuSetQuality(int target)
    {
        int level = QualitySettings.GetQualityLevel();
        while (level != target)
        {
            int direction = Math.Sign(target - level);
            ClickRequired(direction > 0 ? "QualityLevelUp" : "QualityLevelDown");
            level += direction;
            Require(QualitySettings.GetQualityLevel() == level, "Не переключилось качество графики");
        }
    }

    // Sample multiple rows in a single canvas pass without changing preferences.
    private void MenuExamples(string id, params (Text Label, string[] Values)[] rows)
    {
        var original = rows.Select(row => row.Label.text).ToArray();
        try
        {
            for (int i = 0; i < rows.Max(row => row.Values.Length); i++)
            {
                foreach (var (label, values) in rows)
                {
                    if (i >= values.Length) continue;
                    Require(label.isActiveAndEnabled, "Скрыто поле " + label.name);
                    label.text = values[i];
                    Require(label.text != values[i], "Пропущен перевод " + label.name + " " + values[i]);
                }
                Inspect(id + i, true);
            }
        }
        finally
        {
            for (int i = 0; i < rows.Length; i++) rows[i].Label.text = original[i];
        }
    }

    private IEnumerable<float> MenuCareer(bool marines)
    {
        var start = StartMenuControl.Instance;
        ClickRequired("BattleRetireButton");
        yield return 0.1f;
        ClickRequired("YesButton");
        yield return 0.1f;
        if (!marines) Inspect("career.factions");
        ClickRequired("Canvas/LoyaltySelectMenu/" + (Vc ? "NVAButton" : "USAButton"));
        yield return 0.1f;
        Require(GameManager.Instance.Faction == (Vc ? 2 : 1), "Выбрана неверная сторона");
        if (!marines)
        {
            Inspect("career.branches");
            var branches = Vc
                ? new[] { "VietcongButton", "NVAButton", "PathetLaoButton", "AirForceButton" }
                : new[] { "ArmyButton", "MarineCorpsButton",
                    "Canvas/ArmyBranchSelectMenuOn/CorpsSelectMenuUS/CorpTextButtons/ArmoredCavalry",
                    "Special Forces", "MRFButton", "NavyButton", "ArmyAviatorButton",
                    "MarineCorpsAviatorButton", "AirForceButton", "AirAmericabutton" };
            for (int i = 0; i < branches.Length; i++)
            {
                ClickRequired(branches[i]);
                ClickRequired("InfoButton");
                yield return 0.08f;
                Require(start.CorpsInfoScreenMain.activeInHierarchy, "Не открылись сведения " + branches[i]);
                Inspect("career.info" + i);
                if (!Vc && i == 2 && !start.CorpsInfoScreensUS[4].activeInHierarchy)
                {
                    Note("Update 63 не показывает текст бронекавалерии через кнопку «Сведения».");
                    var card = start.CorpsInfoScreensUS[4];
                    card.SetActive(true);
                    try { Inspect("career.acav", true); }
                    finally { card.SetActive(false); }
                }
                ClickRequired("Canvas/CorpsInfoMain/BackButton");
            }
        }
        ClickRequired(Vc ? "VietcongButton" : marines ? "MarineCorpsButton" : "ArmyButton");
        Require(!LoadManager.Instance.CorpsChangeLoadGame, "Включён режим смены рода войск сохранённой игры");
        // ConfirmBranch persists this preference even before starting a new game.
        string key = Vc ? "UArmyBranchType" : "CArmyBranchType";
        int oldBranch = PlayerPrefs.GetInt(key, -1);
        try { ClickRequired("ConfirmButton"); }
        finally
        {
            if (oldBranch >= 0)
            {
                PlayerPrefs.SetInt(key, oldBranch);
                PlayerPrefs.Save();
            }
        }
        yield return 0.1f;
        Require(start.NewGameMenu.activeInHierarchy, "Не открылись настройки новой карьеры");
        Inspect(marines ? "career.marinesSetup" : "career.setup");
        if (!Vc) MenuBases(start, marines);
        if (!marines)
        {
            MenuCycle("career.mode", start.HardcoreModeDisplay, "ModeLevelUp", 2);
            MenuQuality("career.quality", start.QualityLevelDisplayNewGame);
        }
        SceneManager.LoadScene("StartMenu");
        yield return 0.1f;
        foreach (var wait in SelectSide()) yield return wait;
    }

    private void MenuBases(StartMenuControl start, bool marines)
    {
        var bases = start.refStartMenuBaseSelect;
        var names = marines ? bases.MarineCorpsBaseNames : bases.ArmyBaseNames;
        string id = marines ? "career.marineBase" : "career.armyBase";
        Require(GameManager.Instance.ArmyBranchUS == (marines ? 2 : 1) && names.Count > 1, "Неверный список баз");
        MenuCycle(id, bases.BaseSelectedDisplay, "DeploymentBaseUp", names.Count);
        // Zero selects Random. The last serialized name is not reachable in Update 63.
        MenuExamples(id + "Hidden", (bases.BaseSelectedDisplay, new[] { names[names.Count - 1] }));
    }

    private IEnumerable<float> MenuSlots()
    {
        var start = StartMenuControl.Instance;
        var us = start.SavedGameCSAInfo;
        var vc = start.SavedGameUnionInfo;
        var controls = new[] { start.NoSavedCSAGamesText, start.SavedCSAGameName, us.gameObject,
            start.NoSavedUnionGamesText, start.SavedUnionGameName, vc.gameObject };
        var states = controls.Select(o => o.activeSelf).ToArray();
        string oldUS = us.text, oldVC = vc.text;
        try
        {
            // This handler is normally immediately followed by loading the selected save.
            if (PlayerPrefs.GetInt("GameSavedCSA") == 1 || PlayerPrefs.GetInt("GameSavedUSA") == 1)
            {
                start.LoadGameButtonClick();
                yield return 0.1f;
                Require(start.LoadGameMenu.activeInHierarchy, "Не открылись реальные ячейки");
                Inspect("slots.active", true);
            }
            start.MainMenu.SetActive(false);
            start.LoadGameMenu.SetActive(true);
            for (int i = 0; i < controls.Length; i++) controls[i].SetActive(i % 3 == 0);
            yield return 0.08f;
            Inspect("slots.empty", true);
            for (int i = 0; i < controls.Length; i++) controls[i].SetActive(i % 3 != 0);
            us.text = "Rank: 4 Xp: 12345.5 12/4/2026 9:05";
            vc.text = "Rank: 12 Xp: 9876543210 2/27/2026 19:42";
            yield return 0.08f;
            Require(us.text.Contains("4.12.2026 9:05") && vc.text.Contains("27.2.2026 19:42"),
                "Неверный порядок даты или времени в ячейках");
            Inspect("slots.filled", true);
            vc.text = "Rank: 12 Xp: 98765,5";
            Require(vc.text.Contains("98765,5") && vc.text.Contains("Опыт"), "Неверная ячейка без даты");
            Inspect("slots.noDate", true);
            start.LoadGameMenu.SetActive(false);
            var warning = Vc ? start.OverwriteWarningUnion : start.OverwriteWarning;
            warning.SetActive(true);
            yield return 0.08f;
            Inspect("slots.overwrite", true);
        }
        finally
        {
            start.OverwriteWarning.SetActive(false);
            start.OverwriteWarningUnion.SetActive(false);
            start.LoadGameMenu.SetActive(false);
            us.text = oldUS;
            vc.text = oldVC;
            for (int i = 0; i < controls.Length; i++) controls[i].SetActive(states[i]);
            start.MainMenu.SetActive(true);
        }
        yield return 0.1f;
    }
}
