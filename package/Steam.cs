using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

internal static class Steam
{
    public static string FindGame()
    {
        string standardSteam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in new[] {
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string,
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string,
            standardSteam
        })
        {
            if (string.IsNullOrEmpty(root))
                continue;
            libraries.Add(root);
            string vdf = ReadIfAvailable(Path.Combine(root, "steamapps", "libraryfolders.vdf"));
            foreach (Match match in Regex.Matches(vdf, @"""path""\s*""([^""]+)""", RegexOptions.IgnoreCase))
                libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
        }

        string manifestName = "appmanifest_" + Installation.AppId + ".acf";
        foreach (string library in libraries)
        {
            string apps = Path.Combine(library, "steamapps");
            var match = Regex.Match(ReadIfAvailable(Path.Combine(apps, manifestName)),
                @"""installdir""\s*""([^""]+)""", RegexOptions.IgnoreCase);
            if (!match.Success)
                continue;
            string path = Path.Combine(apps, "common", match.Groups[1].Value);
            if (File.Exists(Path.Combine(path, Installation.GameExe)))
                return Path.GetFullPath(path);
        }
        foreach (string library in libraries)
        {
            string path = Path.Combine(library, "steamapps", "common", "VietnamWar");
            if (File.Exists(Path.Combine(path, Installation.GameExe)))
                return Path.GetFullPath(path);
        }
        return null;
    }

    private static string ReadIfAvailable(string path)
    {
        try { return File.ReadAllText(path); }
        catch (IOException) { return string.Empty; }
        catch (UnauthorizedAccessException) { return string.Empty; }
    }
}
