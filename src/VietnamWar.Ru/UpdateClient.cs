using System.Diagnostics;
using System.Threading.Tasks;
using BepInEx;
using UnityEngine;

namespace VietnamWar.Ru;

// The worker owns network requests and its window. Only Unity's thread may
// inspect the active menu and request a normal shutdown.
internal static class UpdateClient
{
    private static Process? worker;
    private static Task<string?>? reply;
    private static bool started, offered, waiting;
    private static float next;
    private static bool background;
    private static string? directory;

    internal static void Tick()
    {
        if ((started && worker == null) || Time.realtimeSinceStartup < next) return;
        next = Time.realtimeSinceStartup + 0.5f;
        try
        {
            if (!started)
            {
                started = true;
                var root = Paths.GameRootPath;
                var source = Path.Combine(Paths.PluginPath, "VietnamWar.Ru", "Update.exe");
                if (!File.Exists(source) || !File.Exists(Path.Combine(root, "VietnamWar.Ru.install.json"))) return;
                var dir = Path.Combine(Path.GetTempPath(), "VietnamRu-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                directory = dir;
                var exe = Path.Combine(dir, "Update.exe");
                File.Copy(source, exe);
                worker = Process.Start(new ProcessStartInfo(exe, Environment.ProcessId.ToString()) {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir,
                    RedirectStandardInput = true, RedirectStandardOutput = true
                }) ?? throw new IOException("Не удалось запустить проверку обновлений.");
                reply = worker.StandardOutput.ReadLineAsync();
            }
            if (worker == null) return;
            if (worker.HasExited) { Stop(); return; }
            if (!waiting && reply?.IsCompleted == true)
            {
                var message = reply.GetAwaiter().GetResult();
                if (message == "offer" && !offered) waiting = true;
                else if (message == "ready" && offered && MainMenu())
                {
                    worker.StandardInput.WriteLine("quit");
                    Stop();
                    Application.Quit();
                    return;
                }
                else { Stop(); return; }
            }
            if (waiting && MainMenu())
            {
                waiting = false;
                background = Application.runInBackground;
                offered = true;
                Application.runInBackground = true;
                worker.StandardInput.WriteLine("show");
                reply = worker.StandardOutput.ReadLineAsync();
            }
        }
        catch (Exception ex) { Stop(); Plugin.Logger.LogWarning("Обновление: " + ex.Message); }
    }

    private static void Stop()
    {
        var process = worker;
        worker = null;
        if (offered)
        {
            Application.runInBackground = background;
            offered = false;
        }
        if (process == null) return;
        try { process.StandardInput.Close(); }
        catch (IOException) { }
        var dir = directory!;
        _ = Task.Run(() =>
        {
            using (process)
            {
                if (!process.WaitForExit(30000)) return;
                try
                {
                    File.Delete(Path.Combine(dir, "Update.exe"));
                    Directory.Delete(dir);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        });
    }

    private static bool MainMenu() =>
        Plugin.SceneName == "StartMenu" &&
        GameObject.Find("Canvas/MainMenuOn/QuitButton") != null &&
        GameObject.Find("Canvas/MainMenuOn/SettingsButton") != null &&
        GameObject.Find("Canvas/SettingsMenu") == null;
}
