using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;

internal static class Updater
{
    static readonly string Folder = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Package = Path.Combine(Folder, Release.Setup);
    static readonly string LogPath = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "VietnamWar.Ru", "update.log");

    internal static void Log(string message)
    {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
            File.AppendAllText(LogPath, DateTime.Now.ToString("s") + " " + message + Environment.NewLine);
        } catch (IOException) {} catch (UnauthorizedAccessException) {}
    }

    [STAThread]
    static int Main(string[] args)
    {
        bool interactive = false;
        bool downloaded = false;
        string closedRoot = null;
        try
        {
            if (args.Length == 3 && args[0] == "--verify")
            {
                var r = Release.Parse(File.ReadAllBytes(Path.Combine(args[1], "update.json")),
                    File.ReadAllBytes(Path.Combine(args[1], "update.sig")));
                using (var file = File.OpenRead(Path.Combine(args[1], Release.Setup))) r.Verify(file);
                if (!r.Newer(args[2])) return 2;
                Console.WriteLine(r.EncodeChanges(args[2]));
                return 0;
            }
            if (args.Length != 1) return 2;
            using (var game = Process.GetProcessById(Int32.Parse(args[0])))
            using (var mutex = new Mutex(false, "Local\\VietnamWar.Ru.Update"))
            {
                try { if (!mutex.WaitOne(0)) return 2; }
                catch (AbandonedMutexException) { /* Ownership transferred to this process. */ }
                if (game.ProcessName != "Vietnam War") return 2;
                var root = Path.GetDirectoryName(game.MainModule.FileName);
                var ledger = Path.Combine(root, "VietnamWar.Ru.install.json");
                if (!File.Exists(ledger) || ReadVersion(ledger) != ReleaseVersion.Current) return 2;
                var release = Release.Latest();
                if (release == null || !release.Newer(ReleaseVersion.Current)) return 0;
                // Keep the pipe ASCII even on systems with a legacy console code page.
                Console.WriteLine("offer " + release.tag.Substring(1) + " " + release.size + " " +
                    release.EncodeChanges(ReleaseVersion.Current, Release.ReadPage));
                if (Console.ReadLine() != "download" || game.HasExited) return 0;
                downloaded = true;
                var command = Task.Run(() => Console.ReadLine());
                int last = -1;
                release.Download(Package, delegate(long bytes) {
                    if (command.IsCompleted || game.HasExited) throw new OperationCanceledException();
                    int percent = (int)(bytes * 100 / release.size);
                    if (percent == last) return;
                    last = percent;
                    Console.WriteLine("progress " + percent);
                });
                using (var file = File.Open(Package, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    release.Verify(file);
                    if (command.IsCompleted) return 0;
                    Console.WriteLine("ready");
                    if (command.Result != "quit") return 0;
                    interactive = true;
                    if (!game.WaitForExit(60000)) throw new IOException("Игра не закрылась. Установка отменена.");
                    closedRoot = root;
                    Install(root, release, ledger, file);
                    closedRoot = null;
                }
                Log("Установлен выпуск " + release.tag);
                Restart(root);
            }
            return 0;
        }
        catch (OperationCanceledException) { return 0; }
        catch (Exception ex)
        {
            Log(ex.ToString());
            if (closedRoot != null && CanResume(closedRoot)) {
                if (MessageBox.Show(ex.Message + "\nЗапустить игру с прежним переводом?", "Русификатор Vietnam War",
                    MessageBoxButtons.YesNo) == DialogResult.Yes) {
                    try { Restart(closedRoot); } catch (Exception error) { MessageBox.Show(error.Message); }
                }
            }
            else if (interactive) MessageBox.Show(ex.Message + "\nЖурнал: " + LogPath, "Русификатор Vietnam War");
            return 1;
        }
        finally
        {
            if (downloaded) try { File.Delete(Package); } catch (IOException) {}
        }
    }

    static bool CanResume(string root)
    {
        try {
            if (Running(root) || Directory.GetDirectories(root, "VietnamWar.Ru.setup-*").Length != 0 ||
                ReadVersion(Path.Combine(root, "VietnamWar.Ru.install.json")) != ReleaseVersion.Current) return false;
            Run(root, "--check", false);
            return true;
        } catch (Exception ex) { Log(ex.Message); return false; }
    }

    static string ReadVersion(string path)
    {
        var data = new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(
            File.ReadAllText(path));
        return data.ContainsKey("version") ? data["version"] as string : null;
    }

    static void Install(string root, Release release, string ledger, Stream file)
    {
        if (Directory.GetDirectories(root, "VietnamWar.Ru.setup-*").Length != 0)
            throw new IOException("Остались резервные файлы прежней установки. Проверьте папку " + root);
        release.Verify(file);
        Run(root, "--check", false);
        bool elevate = false;
        try {
            using (File.Open(ledger, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) {}
            using (new FileStream(Path.Combine(root, Path.GetRandomFileName()), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) {}
        } catch (UnauthorizedAccessException) { elevate = true; }
        Run(root, "--install", elevate);
        if (ReadVersion(ledger) != release.tag.Substring(1))
            throw new IOException("Не удалось подтвердить установленную версию.");
        Run(root, "--check", false);
        var installed = Path.Combine(root, @"BepInEx\plugins\VietnamWar.Ru\VietnamWar.Ru.dll");
        if (System.Reflection.AssemblyName.GetAssemblyName(installed).Version.ToString(3) != release.tag.Substring(1))
            throw new InvalidDataException("Версия установленного плагина не совпадает с выпуском.");
    }

    static void Run(string root, string command, bool elevate)
    {
        var info = new ProcessStartInfo(Package, command + " \"" + root + "\"") {
            UseShellExecute = elevate, Verb = elevate ? "runas" : "",
            CreateNoWindow = !elevate, RedirectStandardError = !elevate,
            WorkingDirectory = Environment.SystemDirectory
        };
        using (var process = Process.Start(info))
        {
            var reason = elevate ? "" : process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new IOException("Ошибка установщика " + command + ". Проверьте установку вручную. " + reason);
        }
    }

    static bool Running(string root)
    {
        bool found = false;
        foreach (var process in Process.GetProcessesByName("Vietnam War"))
        {
            using (process)
            {
                try {
                    if (String.Equals(process.MainModule.FileName, Path.Combine(root, "Vietnam War.exe"),
                        StringComparison.OrdinalIgnoreCase)) found = true;
                } catch (InvalidOperationException) {}
            }
        }
        return found;
    }

    static void Restart(string root)
    {
        try {
            if (Running(root)) return;
            Process.Start(new ProcessStartInfo("steam://run/" + Build.SteamApp) { UseShellExecute = true });
            for (int attempt = 0; attempt < 60; attempt++) {
                Thread.Sleep(1000);
                if (Running(root)) return;
            }
            throw new TimeoutException("Steam не запустил выбранную копию игры.");
        } catch (Exception ex) {
            throw new IOException("Не удалось подтвердить запуск игры. Проверьте библиотеку Steam.", ex);
        }
    }
}
