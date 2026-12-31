using System.Diagnostics;
using System.Threading.Tasks;
using BepInEx;
using UnityEngine;

namespace VietnamWar.Ru;

// Unity owns the menu. The separate process can replace the plugin after Unity exits.
internal static class UpdateClient
{
    private static Process? worker;
    private static Task<string?>? reply;
    private static bool started, downloading, cancelling;
    private static GameObject? menuButton;
    private static float next;
    private static string? directory;
    private static string? version;
    private static string notes = "";
    private static int percent;
    private static bool failed;

    internal static void Tick()
    {
        try
        {
            if (Time.realtimeSinceStartup >= next)
            {
                next = Time.realtimeSinceStartup + 0.2f;
                menuButton = FindMenuButton();
                if (!menuButton && downloading) Cancel();
            }
            if (!started) Start();
            if (worker != null) ReadWorker();
            // Loading a save can destroy the menu between two visibility checks.
            bool visible = menuButton && menuButton!.activeInHierarchy;
            UpdateMenu.Show(visible, version, notes, downloading, percent, failed, cancelling);
        }
        catch (Exception ex)
        {
            Stop();
            Plugin.Logger.LogWarning("Обновление: " + ex.Message);
        }
    }

    private static void Start()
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

    private static void ReadWorker()
    {
        if (cancelling)
        {
            if (worker!.HasExited)
            {
                Stop();
                cancelling = false;
                started = false;
            }
            return;
        }
        while (reply?.IsCompleted == true)
        {
            var line = reply.GetAwaiter().GetResult();
            if (line == null) { Stop(); return; }
            var fields = line.Split(' ');
            if (fields[0] == "offer" && fields.Length == 4 && !downloading)
            {
                version = fields[1];
                notes = $"Версия {version}  ·  {long.Parse(fields[2]) / 1048576.0:F1} МБ\n\n" +
                    System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(fields[3]));
                failed = false;
            }
            else if (fields[0] == "progress" && downloading)
                percent = Math.Clamp(int.Parse(fields[1]), 0, 100);
            else if (line == "ready" && downloading && MainMenu())
            {
                worker!.StandardInput.WriteLine("quit");
                downloading = false;
                Stop();
                Application.Quit();
                return;
            }
            else { Stop(); return; }
            reply = worker!.StandardOutput.ReadLineAsync();
        }
    }

    internal static void Action()
    {
        if (cancelling || !MainMenu()) return;
        if (downloading) { Cancel(); return; }
        if (failed)
        {
            failed = started = false;
            version = null;
            return;
        }
        if (worker == null || version == null) return;
        percent = 0;
        downloading = true;
        try { worker.StandardInput.WriteLine("download"); }
        catch (IOException) { Stop(); }
    }

    private static void Cancel()
    {
        downloading = false;
        cancelling = true;
        worker!.StandardInput.Close();
    }

    private static void Stop()
    {
        var process = worker;
        worker = null;
        reply = null;
        if (!cancelling && (downloading || version != null && process != null && process.HasExited))
            failed = true;
        downloading = false;
        version = null;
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

    private static bool MainMenu() => FindMenuButton() != null;

    private static GameObject? FindMenuButton()
    {
        if (Plugin.SceneName != "StartMenu" || !GameObject.Find("Canvas/MainMenuOn/QuitButton") ||
            GameObject.Find("Canvas/SettingsMenu")) return null;
        return GameObject.Find("Canvas/MainMenuOn/SettingsButton");
    }
}
