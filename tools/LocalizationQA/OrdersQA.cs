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
        }
        if (!Vc && r && r.IncomingRadioMsgText)
            Preview("combat.recon", r.OperateAirplaneIncomingRadioMsgUI,
                (r.IncomingRadioMsgText, "BirdDog FAC: 5 enemy squads spotted nearby (see Map)."));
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
