using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace VietnamWar.Ru;

internal static class LanguageMenu
{
    private static RectTransform? root;
    private static Canvas canvas = null!;
    private static Texture2D? us, ru;
    private static bool disabled;

    internal static void Show(bool visible)
    {
        if (disabled) return;
        try
        {
            if (visible && !root)
            {
                canvas = GameObject.Find("Canvas/MainMenuOn").GetComponentInParent<Canvas>().rootCanvas;
                root = UpdateMenu.Rect(canvas.transform, "Languages", 0, 0, 248, 68);
                root.anchorMin = root.anchorMax = root.pivot = Vector2.one;
                if (!us) us = Flag(false);
                if (!ru) ru = Flag(true);
                AddButton("English", 6, us!, false);
                AddButton("Russian", 124, ru!, true);
            }
            if (!root) return;
            if (root!.gameObject.activeSelf != visible) root.gameObject.SetActive(visible);
            if (!visible) return;
            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 2560f, Screen.height / 1440f), .55f, 2f);
            float ratio = scale / Mathf.Max(.01f, canvas.scaleFactor);
            if (Mathf.Abs(root.localScale.x - ratio) > .0001f)
                root.localScale = new Vector3(ratio, ratio, 1);
        }
        catch (Exception ex)
        {
            disabled = true;
            if (root) root!.gameObject.SetActive(false);
            Plugin.Logger.LogError("Выбор языка: " + ex);
        }
    }

    private static void AddButton(string name, int x, Texture2D texture, bool russian)
    {
        var frame = UpdateMenu.Rect(root!, name, x, 6, 112, 58);
        var border = frame.gameObject.AddComponent<Image>();
        border.color = Plugin.Russian == russian ? new Color(1, .81f, .22f) : new Color(.09f, .12f, .18f);
        var flag = UpdateMenu.Rect(frame, "Flag", 3, 3, 106, 52).gameObject.AddComponent<RawImage>();
        flag.texture = texture;
        flag.raycastTarget = false;
        var button = frame.gameObject.AddComponent<Button>();
        button.targetGraphic = flag;
        var colors = button.colors;
        colors.normalColor = colors.selectedColor = Plugin.Russian == russian ? Color.white : new Color(.82f,.82f,.82f);
        colors.highlightedColor = Color.white;
        colors.pressedColor = new Color(.6f, .6f, .6f);
        button.colors = colors;
        button.onClick.AddListener((UnityAction)(() => Plugin.SelectLanguage(russian)));
    }

    private static Texture2D Flag(bool russian)
    {
        const int width = 424, height = 208;
        var pixels = new Color[width * height];
        Color red = russian ? new Color(.84f,.17f,.12f) : new Color(.70f,.13f,.20f);
        Color blue = russian ? new Color(0,.22f,.65f) : new Color(.23f,.23f,.43f);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            Color color = russian
                ? (y < 69 ? Color.white : y < 139 ? blue : red)
                : (y / 16 % 2 == 0 ? red : Color.white);
            if (!russian && x < 168 && y < 112)
            {
                // Nine staggered rows of six and five stars.
                int row = (int)Math.Round((y - 11) / 11.2);
                int offset = row % 2 == 0 ? 14 : 28;
                double dx = Math.IEEERemainder(x - offset, 28);
                double dy = y - 11 - row * 11.2;
                double angle = Math.IEEERemainder(Math.Atan2(dx, -dy), Math.PI * .4);
                bool star = row >= 0 && row < 9 && x >= offset - 6 && x <= 168 - offset + 6 &&
                    Math.Sqrt(dx * dx + dy * dy) * Math.Cos(Math.Abs(angle) - Math.PI * .4) <= 1.9;
                color = star ? Color.white : blue;
            }
            pixels[(height - y - 1) * width + x] = color;
        }
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true);
        texture.SetPixels(new Il2CppStructArray<Color>(pixels));
        texture.Apply(true, true);
        return texture;
    }
}
