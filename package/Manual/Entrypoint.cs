using System;
using System.IO;
using System.Reflection;

namespace Doorstop
{
    // Only the manual ZIP uses this entry point. Run before interop generation.
    internal static class Entrypoint
    {
        public static void Start()
        {
            string core = Path.GetDirectoryName(typeof(Entrypoint).Assembly.Location);
            string loader = Path.GetDirectoryName(core);
            try
            {
                Prepare(loader);
            }
            catch (Exception error)
            {
                // A failed copy must not prevent the game from starting.
                try { File.WriteAllText(Path.Combine(loader, "ManualInstall.log"), error.ToString()); }
                catch (Exception) { }
                return;
            }

            var assembly = Assembly.LoadFrom(Path.Combine(core, "BepInEx.Unity.IL2CPP.dll"));
            assembly.GetType("Doorstop.Entrypoint", true).GetMethod("Start", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, null);
        }

        internal static void Prepare(string loader)
        {
            string source = Path.Combine(Path.GetDirectoryName(loader),
                "Vietnam War_BackUpThisFolder_ButDontShipItWithYourGame", "Managed");
            string target = Path.Combine(loader, "unity-libs");
            var files = Directory.GetFiles(source, "UnityEngine*.dll");
            if (files.Length == 0) throw new FileNotFoundException("UnityEngine*.dll", source);
            Directory.CreateDirectory(target);
            foreach (string file in files)
            {
                var original = new FileInfo(file);
                var copy = new FileInfo(Path.Combine(target, original.Name));
                if (copy.Exists && copy.Length == original.Length && copy.LastWriteTimeUtc == original.LastWriteTimeUtc)
                    continue;
                File.Copy(file, copy.FullName, true);
            }
        }
    }
}
