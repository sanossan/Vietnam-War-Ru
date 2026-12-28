using System;
using System.Diagnostics;
using System.IO;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;

internal static class Updater
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool EnableWindow(IntPtr window, bool enabled);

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
                return r.Newer(args[2]) ? 0 : 2;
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
                Console.WriteLine("offer");
                if (Console.ReadLine() != "show" || game.HasExited) return 0;
                interactive = true;
                Application.EnableVisualStyles();
                using (var prompt = new Prompt(release, Package, game))
                {
                    game.Refresh();
                    var window = game.MainWindowHandle;
                    if (window == IntPtr.Zero) return 2;
                    EnableWindow(window, false);
                    try {
                        if (prompt.ShowDialog() != DialogResult.OK) return 0;
                    } finally {
                        if (!game.HasExited) EnableWindow(window, true);
                    }
                }
                downloaded = true;
                using (var file = File.Open(Package, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    release.Verify(file);
                    Console.WriteLine("ready");
                    if (Console.ReadLine() != "quit") return 0;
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

internal sealed class Prompt : Form
{
    readonly Button accept = new Button { Text = "Обновить и перезапустить", AutoSize = true };
    readonly Button cancel = new Button { Text = "Позже", AutoSize = true };
    readonly ProgressBar bar = new ProgressBar { Dock = DockStyle.Bottom };
    volatile bool cancelled;
    bool running;

    internal Prompt(Release release, string path, Process game)
    {
        Text = "Русификатор Vietnam War — " + ReleaseVersion.Current + " → " + release.tag.Substring(1);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(540, 310);
        MinimumSize = new Size(500, 300);
        Padding = new Padding(14);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange(new Control[] { cancel, accept });
        Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill, Text = release.notes.Replace("\r", "").Replace("\n", "\r\n") });
        Controls.Add(new Label { Dock = DockStyle.Top, Height = 50, Text = String.Format(
            "Доступно обновление ({0:F1} МБ). После загрузки игра закроется и запустится снова через Steam.", release.size / 1048576.0) });
        Controls.Add(bar);
        Controls.Add(buttons);
        CancelButton = cancel;
        cancel.Click += delegate { Close(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (running) { cancelled = true; e.Cancel = true; cancel.Enabled = false; }
        };
        var timer = new System.Windows.Forms.Timer { Interval = 500 };
        timer.Tick += delegate { if (game.HasExited) Close(); };
        timer.Start();
        FormClosed += delegate { timer.Dispose(); };
        accept.Click += async delegate {
            running = true;
            accept.Enabled = false;
            cancel.Text = "Отмена";
            try {
                await Task.Run(delegate {
                    int last = -1;
                    release.Download(path, delegate(long bytes) {
                        if (cancelled) throw new OperationCanceledException();
                        int percent = (int)(bytes * 100 / release.size);
                        if (percent != last) {
                            last = percent;
                            BeginInvoke(new Action(delegate { bar.Value = percent; }));
                        }
                    });
                    using (var file = File.OpenRead(path)) release.Verify(file);
                });
                running = false;
                if (!cancelled) { DialogResult = DialogResult.OK; return; }
            } catch (Exception error) {
                if (!cancelled) {
                    Updater.Log(error.ToString());
                    MessageBox.Show(this, error.Message, "Загрузка отменена");
                }
            }
            running = false;
            try { File.Delete(path); } catch (IOException) {}
            Close();
        };
    }
}
