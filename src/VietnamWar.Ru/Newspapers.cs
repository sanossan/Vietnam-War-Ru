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
        if (!Plugin.Russian || (uint)__1 >= Pages.Length) return;
        try
        {
            if (NewspaperAtlas.GridSize != 8 || __instance.atlasMaterial?.name != "ColorAtlasNewspaper4k"
                || (uint)__0 >= __instance.newspaperObjects.Count) return;
            var renderer = __instance.newspaperObjects[__0];
            if (!renderer) return;
            properties ??= new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties);
            // Restore the atlas first in case loading fails on a reused sheet.
            properties.SetTexture("_MainTex", __instance.atlasMaterial.mainTexture);
            renderer.SetPropertyBlock(properties);
            if (Failed.Contains(__1)) return;
            var page = Pages[__1];
            if (!page) Pages[__1] = page = LoadPage(__1);
            properties.SetTexture("_MainTex", page!);
            properties.SetVector(NewspaperAtlas.MainTexST, new Vector4(1, 1, 0, 0));
            renderer.SetPropertyBlock(properties);
        }
        catch (Exception ex)
        {
            Failed.Add(__1);
            Plugin.Logger.LogWarning($"Газета {__1}: {ex.Message}");
        }
    }

    // Update 63 stores the atlas as bottom-up BC1 blocks. Verify before decoding.
    private static byte[]? atlasBytes;
    private static Color[] ReadCover(int slot)
    {
        if (atlasBytes == null)
        {
            using var file = File.OpenRead(Path.Combine(BepInEx.Paths.GameRootPath,
                "Vietnam War_Data", "sharedassets298.assets.resS"));
            file.Position = 0x6D2D8F8;
            using var reader = new BinaryReader(file);
            var bytes = reader.ReadBytes(8388608);
            if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) !=
                "DE18B09E7F2D9419F68387BF9F379FFBB272DD1ACA9580E1F13D3A1E902768EF")
                throw new InvalidDataException("Атлас журналов изменился");
            atlasBytes = bytes;
        }
        static Color Rgb565(int v) => new Color((v >> 11) / 31f, ((v >> 5) & 63) / 63f, (v & 31) / 31f, 1);
        var colors = new Color[Size * Size];
        var palette = new Color[4];
        int start = (7 - slot / 8) * 128 * 8192 + slot % 8 * 1024;
        for (int y = 0; y < Size; y += 4)
        for (int x = 0; x < Size; x += 4)
        {
            int pos = start + y / 4 * 8192 + x * 2;
            int a = BitConverter.ToUInt16(atlasBytes, pos);
            int b = BitConverter.ToUInt16(atlasBytes, pos + 2);
            palette[0] = Rgb565(a);
            palette[1] = Rgb565(b);
            palette[2] = Color.Lerp(palette[0], palette[1], a > b ? 1f / 3 : 0.5f);
            palette[3] = a > b ? Color.Lerp(palette[0], palette[1], 2f / 3) : Color.black;
            for (int row = 0; row < 4; row++)
            {
                int bits = atlasBytes[pos + 4 + row];
                for (int col = 0; col < 4; col++)
                    colors[(y + row) * Size + x + col] = palette[(bits >> (2 * col)) & 3];
            }
        }
        return colors;
    }

    private static Texture2D LoadPage(int slot)
    {
        bool cover = slot == 24 || slot is >= 32 and <= 43;
        string format = cover ? "rgba" : "gray";
        using var file = File.OpenRead(Path.Combine(folder, $"{slot:D2}.{format}.gz"));
        using var stream = new GZipStream(file, CompressionMode.Decompress);
        var data = new byte[Size * Size * (cover ? 4 : 1)];
        int offset = 0;
        while (offset < data.Length)
        {
            int count = stream.Read(data, offset, data.Length - offset);
            if (count == 0) throw new InvalidDataException("Неполная полоса");
            offset += count;
        }
        if (stream.ReadByte() != -1) throw new InvalidDataException("Неверный размер полосы");
        var colors = cover ? ReadCover(slot) : new Color[data.Length];
        for (int i = 0; i < colors.Length; i++)
        {
            if (cover)
            {
                int j = i * 4;
                if (data[j + 3] != 0)
                    colors[i] = new Color(data[j] / 255f, data[j + 1] / 255f, data[j + 2] / 255f, 1);
                continue;
            }
            float c = data[i] / 255f;
            colors[i] = new Color(c, c, c, 1);
        }
        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.SetPixels(new Il2CppStructArray<Color>(colors));
        texture.Apply(false, true);
        Plugin.Logger.LogInfo($"Загружена полоса № {slot}.");
        return texture;
    }
}
