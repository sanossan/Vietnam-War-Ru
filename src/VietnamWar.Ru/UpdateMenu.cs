using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;

namespace VietnamWar.Ru;

internal static class UpdateMenu
{
    private static RectTransform? panelRoot;
    private static Canvas canvas = null!;
    private static Text status = null!, details = null!, action = null!, toggle = null!;
    private static GameObject box = null!;
    private static bool disabled;
    private static readonly Color Red = new(1f, 0.06f, 0.06f);

    internal static void Show(bool visible, string? version, string notes, bool downloading,
        int percent, bool failed, bool cancelling)
    {
        LanguageMenu.Show(visible);
        if (disabled) return;
        if (!visible)
        {
            if (panelRoot && panelRoot!.gameObject.activeSelf)
            {
                box.SetActive(false);
                panelRoot.gameObject.SetActive(false);
            }
            return;
        }
        try
        {
            if (!panelRoot) Build();
            var root = panelRoot!.gameObject;
            if (!root.activeSelf) root.SetActive(true);
            float scale = Mathf.Clamp(Screen.height / 1440f, 0.82f, 2f);
            float ratio = scale / Mathf.Max(0.01f, canvas.scaleFactor);
            if (Mathf.Abs(panelRoot.localScale.x - ratio) > 0.0001f)
                panelRoot.localScale = new Vector3(ratio, ratio, 1);
            bool available = version != null;
            Active(status.gameObject, available || cancelling || failed);
            Set(status, cancelling ? "Отмена загрузки…" : failed ? "Не удалось загрузить обновление" :
                downloading ? $"Загрузка {percent}% · затем перезапуск" :
                available ? "Доступна версия " + version : "");
            Set(action, failed ? "ПОВТОРИТЬ" : downloading ? "ОТМЕНА" : "ОБНОВИТЬ");
            Active(toggle.transform.parent.gameObject, available && !cancelling);
            Active(action.transform.parent.gameObject, (available || failed) && !cancelling);
            if (!available || cancelling) Active(box, false);
            Set(toggle, box.activeSelf ? "СКРЫТЬ СПИСОК" : "СПИСОК ИЗМЕНЕНИЙ");
            if (available && details.text != notes)
            {
                details.text = notes;
                details.rectTransform.sizeDelta = new Vector2(328, Mathf.Max(190, details.preferredHeight + 10));
                details.rectTransform.anchoredPosition = Vector2.zero;
            }
        }
        catch (Exception ex)
        {
            disabled = true;
            if (panelRoot) panelRoot!.gameObject.SetActive(false);
            Plugin.Logger.LogError("Меню обновления: " + ex);
        }
    }

    private static void Active(GameObject obj, bool value)
    {
        if (obj.activeSelf != value) obj.SetActive(value);
    }

    private static void Set(Text label, string value)
    {
        if (label.text != value) label.text = value;
    }

    private static void Build()
    {
        // Reuse the game's screen-space canvas and its existing input raycaster.
        canvas = GameObject.Find("Canvas/MainMenuOn").GetComponentInParent<Canvas>().rootCanvas;
        panelRoot = Rect(canvas.transform, "RuUpdate", 0, 0, 390, 320);
        var parent = panelRoot;
        var current = Label(parent, "RuCurrent", 7, 7, 355, 22, 16, Color.black);
        current.text = (Plugin.Russian ? "Версия русификатора " : "Russian language pack ") + ReleaseVersion.Current;
        status = Label(parent, "RuAvailable", 7, 27, 375, 22, 16, Red);
        toggle = ButtonLabel(parent, "RuChanges", 6, 185, ToggleNotes);
        toggle.text = "СПИСОК ИЗМЕНЕНИЙ";
        action = ButtonLabel(parent, "RuAction", 199, 110, UpdateClient.Action);
        var panel = Rect(parent, "RuNotes", 6, 85, 352, 224);
        box = panel.gameObject;
        box.AddComponent<Image>().color = new Color(0.035f, 0.05f, 0.065f, 0.95f);
        var viewport = Rect(panel, "Viewport", 12, 12, 328, 200);
        viewport.gameObject.AddComponent<RectMask2D>();
        details = Label(viewport, "RuBody", 0, 0, 328, 200, 16, Color.white);
        details.fontStyle = FontStyle.Normal;
        details.alignment = TextAnchor.UpperLeft;
        details.horizontalOverflow = HorizontalWrapMode.Wrap;
        details.raycastTarget = true;
        var scroll = box.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = details.rectTransform;
        scroll.horizontal = false;
        scroll.scrollSensitivity = 28;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        box.SetActive(false);
        Plugin.Logger.LogInfo("Главное меню: русификатор " + ReleaseVersion.Current);
    }

    private static void ToggleNotes()
    {
        bool open = !box.activeSelf;
        box.SetActive(open);
        toggle.text = open ? "СКРЫТЬ СПИСОК" : "СПИСОК ИЗМЕНЕНИЙ";
    }

    internal static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
    {
        var rect = new GameObject(name).AddComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(w, h);
        return rect;
    }

    private static Text Label(Transform parent, string name, float x, float y, float w, float h, int size, Color color)
    {
        var text = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Text>();
        text.font = Plugin.Cyrillic;
        text.supportRichText = false;
        text.fontStyle = FontStyle.Bold;
        text.fontSize = size;
        text.color = color;
        text.alignment = TextAnchor.MiddleLeft;
        text.raycastTarget = false;
        return text;
    }

    private static Text ButtonLabel(Transform parent, string name, float x, float width, Action handler)
    {
        var rect = Rect(parent, name, x, 54, width, 25);
        var background = rect.gameObject.AddComponent<Image>();
        background.color = Color.white;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        var colors = button.colors;
        colors.normalColor = colors.selectedColor = Color.black;
        colors.highlightedColor = new Color(0.22f, 0.22f, 0.22f);
        colors.pressedColor = new Color(0.35f, 0.15f, 0.15f);
        button.colors = colors;
        button.onClick.AddListener((UnityAction)handler);
        var label = Label(rect, name + "Text", 0, 0, width, 25, 15, Red);
        label.alignment = TextAnchor.MiddleCenter;
        return label;
    }
}
