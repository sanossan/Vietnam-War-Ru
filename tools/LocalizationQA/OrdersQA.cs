using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class QaStep
{
    [HideFromIl2Cpp]
    private IEnumerable<float> CheckOrders()
    {
        if (!Vc) CheckBroadcastHint();
        var squad = SquadUI.Instance;
        if (squad && squad.SquadMembersUI && squad.SquadButton && !squad.SquadMembersUI.activeSelf &&
            SquadManager.Instance && GameManager.Instance.ArmyBranchUS != 5 && !GameManager.Instance.InUSA)
        {
            // T is handled inline in PlayerUI. Only display the existing squad.
            var panels = new[] { squad.SquadButton, squad.SquadMembersUI, squad.DogUI };
            var states = panels.Select(p => p && p.activeSelf).ToArray();
            try
            {
                squad.SquadUpdateUI();
                squad.SquadMembersUI.SetActive(true);
                squad.SquadButton.SetActive(false);
                if (squad.DogUI) squad.DogUI.SetActive(false);
                yield return .15f;
                WorldPanel("combat.squadRoster", squad.SquadMembersUI, true);
                Text? status = null;
                foreach (var t in squad.DeathInjuryTexts)
                    if (t && t.transform.parent.gameObject.activeInHierarchy) { status = t; break; }
                if (status)
                {
                    var label = status!;
                    var old = (label.text, label.fontSize, label.gameObject.activeSelf);
                    try
                    {
                        label.gameObject.SetActive(true);
                        foreach (var (source, expected, size) in new[] {
                            ("Follow","Следом",18), ("Moving","В пути",18), ("Combat","В бою",18), ("Panic","Паника",18),
                            ("Hosp.","Госп.",26), ("W.I.A.","Ранен",26), ("K.I.A.","Погиб",26), ("M.I.A.","ПБВ",26) })
                        {
                            label.fontSize = size;
                            label.text = source;
                            Require(label.text == expected, $"Статус {source} отображён как «{label.text}».");
                            Inspect("combat.status." + source.Replace(".", ""), true, label.transform);
                        }
                    }
                    finally
                    {
                        label.text = old.text;
                        label.fontSize = old.fontSize;
                        label.gameObject.SetActive(old.activeSelf);
                    }
                }
                else Gap("combat.status", "В списке нет видимого места для статуса бойца.");
            }
            finally
            {
                for (int i = 0; i < panels.Length; i++)
                    if (panels[i]) panels[i].SetActive(states[i]);
            }
        }
        else Gap("combat.squadRoster", "Список бойцов по T недоступен.");

        var r = RadioUI.Instance;
        var manager = RadioManager.Instance;
        if (r && manager && !Vc && r.OperateRadioUI && !r.OperateRadioUI.activeSelf &&
            manager.ActiveRadioChannel >= 0 && manager.ActiveRadioChannel < 9 &&
            manager.ChannelNames.Count >= 9 && manager.ChannelTransmitable.Count >= 9 &&
            r.ChannelUI.Count >= 9 && r.FrequencyText && r.ChannelNameText && r.TransmitButton)
        {
            int channel = manager.ActiveRadioChannel;
            float frequency = manager.Frequency;
            bool transmit = r.TransmitButton.interactable;
            var oldName = r.ChannelNameText.text;
            var oldFrequency = r.FrequencyText.text;
            var controls = new List<GameObject> { r.OperateRadioUI, r.ChannelNameText.gameObject,
                r.FrequencyText.gameObject, r.TransmitHQRequestUI, r.TransmitSectorBasesUI,
                r.TransmitSectorFieldCommandUI, r.TransmitSectorArtilleryUI };
            for (int i = 0; i < 9; i++) controls.Add(r.ChannelUI[i]);
            var state = controls.Select(p => p && p.activeSelf).ToArray();
            var expected = new[] { "Радио Ханоя", "Помехи", "Помехи", "Авиация / Agent Orange",
                "База огневой поддержки", "Командование базы", "Снабжение", "Полевое командование",
                "Радио AFVN" };
            try
            {
                bool diagnostic = !r.NearRadioButton_US || !r.NearRadioButton_US.isActiveAndEnabled ||
                    !r.NearRadioButton_US.interactable;
                r.UseRadioButtonClick();
                yield return .12f;
                if (!r.FrequencyText.isActiveAndEnabled || !r.ChannelNameText.isActiveAndEnabled)
                {
                    diagnostic = true;
                    r.FrequencyText.gameObject.SetActive(true);
                    r.ChannelNameText.gameObject.SetActive(true);
                }
                Note("Рация США, переключение Y/U через обработчики игры. Диагностика: " + diagnostic);
                for (int i = 0; i < channel; i++) r.FrequencyDownButtonClick();
                for (int current = 0; current < expected.Length; current++)
                {
                    if (current != 0) r.FrequencyUpButtonClick();
                    Require(manager.ActiveRadioChannel == current, "Канал не переключился.");
                    Require(r.ChannelNameText.text == expected[current], $"Канал {current}: {r.ChannelNameText.text}");
                    Require(r.FrequencyText.text.Replace(',', '.') == "Частота (МГц): " +
                        manager.Frequency.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                        "Частота рации: " + r.FrequencyText.text);
                    WorldPanel("combat.channel" + current, r.OperateRadioUI, diagnostic);
                }
                r.FrequencyDownButtonClick();
                Require(manager.ActiveRadioChannel == 7, "Канал не переключился вниз.");
                if (!r.FrequencyText.isActiveAndEnabled || !r.ChannelNameText.isActiveAndEnabled)
                    Gap("combat.radioDisplay", "Поля канала или частоты скрыты.");
            }
            finally
            {
                manager.ActiveRadioChannel = channel;
                manager.Frequency = frequency;
                r.ChannelNameText.text = oldName;
                r.FrequencyText.text = oldFrequency;
                r.TransmitButton.interactable = transmit;
                for (int i = 0; i < controls.Count; i++)
                    if (controls[i]) controls[i].SetActive(state[i]);
            }
        }
        else if (!Vc) Gap("combat.channels", "Нет доступной рации США с девятью каналами.");
        if (Vc && r && r.NearRadioButton_VC && r.NearRadioButton_VC.isActiveAndEnabled)
            WorldPanel("combat.radioPrompt", r.NearRadioUI_VC);
        var q = QuickTextUI.Instance;
        if (q && q.QuickTextDisplay)
        {
            var messages = Vc
                ? new[] { "Mi8: Airlift inbound...", "Reinforcements inbound", "Ammo Resupply incoming...", "Artillery out of range" }
                : new[] { "PRR9 Battery: 67%", "PRR9: dist 516m, elev -12m", "Medevac inbound...",
                    "Ammo Resupply incoming...", "Airdrop incoming...", "Khe Sanh: Out of range",
                    "Khe Sanh: out of range", "Zeta-7: Out of range", "Radioman called in artillery support" };
            for (int i = 0; i < messages.Length; i++)
                Preview("combat.reply" + i, q.QuickTextDisplayUI, (q.QuickTextDisplay, messages[i]));
            RadioSamples("combat.fire", q.QuickTextDisplayUI, q.QuickTextDisplay,
                ("Artillery: Affirmative", "Артиллерия: принято"),
                ("Artillery: Negative", "Артиллерия: отказано"),
                ("Artillery Barrage Starting!", "Начинается артобстрел!"),
                ("Artillery out of range", "Артиллерия не достаёт до цели"),
                ("Khe Sanh: Affirmative", "Кхешань: принято"),
                ("Firebase A2: Affirmative!", "БОП A2: принято"),
                ("A Shau SF Camp: Negative", "Лагерь спецназа Ашау: отказано"),
                ("Khe Sanh: Out of range", "Кхешань: цель вне дальности огня"),
                ("Zeta-7: Negative", "Zeta-7: отказано"),
                ("Reinforcements arrived", "Подкрепление прибыло"));
            if (!Vc)
                RadioSamples("combat.airNaval", q.QuickTextDisplayUI, q.QuickTextDisplay,
                    ("FAC: Affirmative", "Авианаводчик: принято"),
                    ("FAC: Negative", "Авианаводчик: отказано"),
                    ("No FAC BirdDog near", "Поблизости нет авианаводчика «Бёрд-Дог»"),
                    ("Pilot: Affirmative", "Лётчик: принято"),
                    ("USS New Jersey: Affirmative", "«Нью-Джерси»: принято"));
        }
        else Gap("combat.reply", "Нет панели ответов по рации.");
        if (!Vc && r)
            RadioSamples("combat.recon", r.OperateAirplaneIncomingRadioMsgUI, r.IncomingRadioMsgText,
                ("BirdDog FAC: No enemies spotted nearby.", "«Бёрд-Дог»: противник поблизости не обнаружен."),
                ("BirdDog FAC: An enemy squad spotted nearby (see Map).", "«Бёрд-Дог»: рядом замечено вражеское отделение. См. карту."),
                ("BirdDog FAC: 5 enemy squads spotted nearby (see Map).", "«Бёрд-Дог»: рядом замечены вражеские отделения (5). См. карту."),
                ("Khe Sanh is under attack! Request air supprt!", "Кхешань под ударом! Запрашиваем поддержку с воздуха!"),
                ("Pilot Downed! Request rescue!", "Лётчик сбит! Срочно нужна эвакуация!"),
                ("Request urgent close air support!", "Срочно нужна поддержка с воздуха!"),
                ("You are leaving the province, get back to your AO now!", "Вы покидаете провинцию. Вернитесь в район операции!"),
                ("Get back to your base now! AWOL won't be tolerated!", "Немедленно на базу! Самоволка запрещена!"),
                ("I'm reporting you to the commanding officer. Deserters will be court martialed!", "Я доложу командиру! За дезертирство вас ждёт трибунал!"));
    }

    // Cyrillic alone does not catch an untranslated sender followed by a Russian reply.
    [HideFromIl2Cpp]
    private void RadioSamples(string id, GameObject panel, Text label, params (string source, string expected)[] cases)
    {
        if (!panel || !label) { Gap(id, "Нет поля радиосообщения."); return; }
        bool active = panel.activeSelf;
        string saved = label.text;
        try
        {
            if (!active) panel.SetActive(true);
            if (!label.isActiveAndEnabled) { Gap(id, "Поле радиосообщения скрыто."); return; }
            for (int i = 0; i < cases.Length; i++)
            {
                var (source, expected) = cases[i];
                label.text = source;
                Require(label.text == expected, $"{id}: «{source}» → «{label.text}», ожидалось «{expected}».");
                WorldPanel(id + i, panel, true);
            }
        }
        finally
        {
            label.text = saved;
            if (!active) panel.SetActive(false);
        }
    }

    private void CheckBroadcastHint(bool construction = false)
    {
        // End toggles the receiver. Only reveal the shortcut, never start playback.
        foreach (var obj in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Text>(), true))
        {
            if (!obj || obj.name != "BroadcastHintText") continue;
            var hint = obj.TryCast<Text>();
            if (!hint) continue;
            var hidden = new List<GameObject>();
            for (var p = hint!.transform; p && !p.gameObject.activeInHierarchy; p = p.parent)
                if (!p.gameObject.activeSelf) hidden.Add(p.gameObject);
            try
            {
                for (int i = hidden.Count - 1; i >= 0; i--) hidden[i].SetActive(true);
                if (hint.isActiveAndEnabled)
                {
                    if (construction) Inspect("equipment.build.radio", true);
                    else Inspect("combat.broadcastHint", hidden.Count != 0, hint.transform.parent);
                    if (hint.text != "AFVN (End)") Gap("combat.broadcastHint", "Проверьте название клавиши End: " + hint.text);
                    return;
                }
            }
            finally { foreach (var panel in hidden) panel.SetActive(false); }
        }
        Gap("combat.broadcastHint", "Подсказка клавиши End не найдена.");
    }
}
