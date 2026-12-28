using System.IO.Compression;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace VietnamWar.Ru;

internal static class Newspapers
{
    private const int Size = 512;
    private static readonly Texture2D?[] Pages = new Texture2D[64];
    private static readonly HashSet<int> Failed = new();
    private static string folder = "";
    private static MaterialPropertyBlock? properties;

    internal static void Install(Harmony harmony, string directory)
    {
        folder = Path.Combine(directory, "newspapers");
        try
        {
            var method = AccessTools.DeclaredMethod(typeof(NewspaperAtlas), "SetTextureIndex",
                new[] { typeof(int), typeof(int) });
            if (method == null) throw new MissingMethodException("NewspaperAtlas.SetTextureIndex");
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(Newspapers), nameof(Show)));
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Перевод газет недоступен: {ex.Message}");
        }
    }

    // Keep the game's choice of issue and all unrelated per-renderer properties.
    private static void Show(NewspaperAtlas __instance, int __0, int __1)
    {
        if ((uint)__1 >= Pages.Length || Failed.Contains(__1)) return;
        try
        {
            if (NewspaperAtlas.GridSize != 8 || __instance.atlasMaterial?.name != "ColorAtlasNewspaper4k"
                || (uint)__0 >= __instance.newspaperObjects.Count) return;
            var renderer = __instance.newspaperObjects[__0];
            if (!renderer) return;
            properties ??= new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties);
            if (__1 == 24 || __1 is >= 32 and <= 43)
            {
                // A magazine can reuse a renderer previously showing a newspaper.
                properties.SetTexture("_MainTex", __instance.atlasMaterial.mainTexture);
            }
            else
            {
                var page = Pages[__1];
                if (!page) Pages[__1] = page = LoadPage(__1);
                properties.SetTexture("_MainTex", page!);
                properties.SetVector(NewspaperAtlas.MainTexST, new Vector4(1, 1, 0, 0));
            }
            renderer.SetPropertyBlock(properties);
        }
        catch (Exception ex)
        {
            Failed.Add(__1);
            Plugin.Logger.LogWarning($"Газета {__1}: {ex.Message}");
        }
    }

    private static Texture2D LoadPage(int slot)
    {
        using var file = File.OpenRead(Path.Combine(folder, $"{slot:D2}.gray.gz"));
        using var stream = new GZipStream(file, CompressionMode.Decompress);
        var gray = new byte[Size * Size];
        int offset = 0;
        while (offset < gray.Length)
        {
            int count = stream.Read(gray, offset, gray.Length - offset);
            if (count == 0) throw new InvalidDataException("Неполная полоса");
            offset += count;
        }
        if (stream.ReadByte() != -1) throw new InvalidDataException("Неверный размер полосы");
        var colors = new Color[gray.Length];
        for (int i = 0; i < colors.Length; i++)
        {
            float c = gray[i] / 255f;
            colors[i] = new Color(c, c, c, 1);
        }
        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.SetPixels(new Il2CppStructArray<Color>(colors));
        texture.Apply(false, true);
        Plugin.Logger.LogInfo($"Загружена газета № {slot}.");
        return texture;
    }
}
