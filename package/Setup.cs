using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Setup
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && !args[0].StartsWith("--gui-", StringComparison.Ordinal))
        {
            try
            {
                string game = args.Length > 1 ? args[1] : Steam.FindGame();
                switch (args[0])
                {
                    case "--check": WriteResult(Console.OpenStandardOutput(), Installation.Install(game, true)); break;
                    case "--install": WriteResult(Console.OpenStandardOutput(), Installation.Install(game, false)); break;
                    case "--uninstall": WriteResult(Console.OpenStandardOutput(), Installation.Uninstall(game)); break;
                    default: return 2;
                }
                return 0;
            }
            catch (Exception error)
            {
                WriteResult(Console.OpenStandardError(), error.Message);
                return 1;
            }
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool resumed = args.Length == 2 && (args[0] == "--gui-install" || args[0] == "--gui-uninstall");
        string path = null;
        try { path = resumed ? args[1] : Steam.FindGame(); }
        catch (Exception) { }
        using (var window = new SetupWindow(path, resumed ? args[0] : null))
            Application.Run(window);
        return 0;
    }

    private static void WriteResult(Stream stream, string message)
    {
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            writer.WriteLine(message);
    }
}

internal sealed class SetupWindow : Form
{
    private readonly TextBox folder;
    private readonly Button browse;
    private readonly FlowLayoutPanel buttons;
    private readonly Label status;
    private bool busy;
    private bool mayElevate;

    public SetupWindow(string path, string resumeAction)
    {
        Text = "Vietnam War — русский язык";
        ClientSize = new Size(565, 202);
        AutoScaleMode = AutoScaleMode.Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        mayElevate = resumeAction == null;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 5 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);

        layout.Controls.Add(new Label { Text = "Папка игры", AutoSize = true }, 0, 0);
        folder = new TextBox { Text = path ?? string.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        layout.Controls.Add(folder, 0, 1);
        browse = new Button { Text = "Выбрать…", AutoSize = true };
        browse.Click += (sender, e) => Browse();
        layout.Controls.Add(browse, 1, 1);
        status = new Label { Text = path == null ? "Выберите папку с Vietnam War.exe." : "Закройте игру перед изменением русификатора.",
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        layout.Controls.Add(status, 0, 2);
        layout.SetColumnSpan(status, 2);

        const string terms = "условия Microsoft .NET";
        var notice = new LinkLabel {
            AutoSize = true, Margin = new Padding(3, 0, 3, 8),
            Text = "Устанавливая русификатор, вы принимаете " + terms + "."
        };
        notice.LinkArea = new LinkArea(notice.Text.IndexOf(terms, StringComparison.Ordinal), terms.Length);
        notice.LinkClicked += (sender, e) => ShowLicenses("Microsoft.NET-Library.txt");
        layout.Controls.Add(notice, 0, 3);
        layout.SetColumnSpan(notice, 2);

        buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        var install = new Button { Text = "Установить / обновить", AutoSize = true };
        var uninstall = new Button { Text = "Удалить", AutoSize = true };
        install.Click += async (sender, e) => await RunOperation(false);
        uninstall.Click += async (sender, e) => await RunOperation(true);
        buttons.Controls.Add(install);
        buttons.Controls.Add(uninstall);
        var licenses = new Button { Text = "Лицензии", AutoSize = true };
        licenses.Click += (sender, e) => ShowLicenses("README.txt");
        buttons.Controls.Add(licenses);
        layout.Controls.Add(buttons, 0, 4);
        layout.SetColumnSpan(buttons, 2);
        FormClosing += (sender, e) => { e.Cancel = busy; };
        if (resumeAction != null)
            Shown += async (sender, e) => await RunOperation(resumeAction == "--gui-uninstall");
        else
            ActiveControl = path == null ? browse : install;
    }

    private static string DocumentTitle(string name)
    {
        switch (name)
        {
            case "README.txt": return "Обзор лицензий и исходного кода";
            case "LICENSE": return "MIT — оригинал на английском";
            case "LICENSE.ru.md": return "MIT — русский перевод";
            case "Apache-2.0.txt": return "Apache License 2.0";
            case "BepInEx-LGPL-2.1.txt": return "BepInEx — LGPL 2.1";
            case "UnityDoorstop-LGPL-2.1.txt": return "UnityDoorstop — LGPL 2.1";
            case "Il2CppInterop-GPL-3.0.txt": return "Il2CppInterop — GPL 3.0";
            case "Il2CppInterop-LGPL-3.0.txt": return "Il2CppInterop — LGPL 3.0";
            case "Microsoft.NET-Library.txt": return "Microsoft .NET — условия лицензии";
            case "Microsoft.NET-Libraries-Notices.txt": return "Microsoft .NET — уведомления для библиотек";
            case "Microsoft.NET-Runtime-Notices.txt": return "Microsoft .NET — уведомления для среды выполнения";
            case "Microsoft.NET-Windows-Notices.txt": return "Microsoft .NET — уведомления для Windows";
            case "MsQuic-Notices.txt": return "MsQuic — уведомления";
            case "ThirdPartyNotices.txt": return "Лицензии и уведомления сторонних компонентов";
            default: return name;
        }
    }

    private void ShowLicenses(string first)
    {
        const string prefix = "VietnamWar.Ru.Licenses/";
        try
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            using (var captionFont = new Font("Segoe UI", 10, FontStyle.Bold))
            using (var listFont = new Font("Segoe UI", 12))
            using (var dialog = new Form { Text = "Лицензии — Vietnam War RU", ClientSize = new Size(780, 570),
                MinimumSize = new Size(540, 300),
                StartPosition = FormStartPosition.CenterParent, MinimizeBox = false })
            {
                var header = new TableLayoutPanel {
                    Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(14, 12, 14, 12),
                    ColumnCount = 2, RowCount = 1, TabIndex = 0,
                    BackColor = SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(229, 240, 252)
                };
                header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                header.Controls.Add(new Label {
                    Text = "Выберите &документ", AutoSize = true, Font = captionFont, TabIndex = 0,
                    Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 14, 0)
                }, 0, 0);
                var list = new ComboBox {
                    Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
                    Font = listFont, FormattingEnabled = true, AccessibleName = "Выберите документ",
                    TabIndex = 1, Margin = Padding.Empty, MaxDropDownItems = 14
                };
                list.Format += (sender, e) => e.Value = DocumentTitle((string)e.ListItem);
                header.Controls.Add(list, 1, 0);
                var body = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false,
                    BackColor = SystemColors.Window, Font = SystemFonts.MessageBoxFont, TabIndex = 1 };
                dialog.Controls.Add(body);
                dialog.Controls.Add(header);
                foreach (var entry in archive.Entries.OrderBy(item => item.Name != "README.txt")
                    .ThenBy(item => !item.Name.StartsWith("LICENSE", StringComparison.Ordinal)).ThenBy(item => item.Name))
                {
                    if (entry.FullName == prefix + entry.Name)
                    {
                        list.Items.Add(entry.Name);
                        int width = TextRenderer.MeasureText(DocumentTitle(entry.Name), listFont).Width;
                        list.DropDownWidth = Math.Max(list.DropDownWidth, width + SystemInformation.VerticalScrollBarWidth + 12);
                    }
                }
                list.SelectedIndexChanged += (sender, e) => {
                    using (var reader = new StreamReader(archive.GetEntry(prefix + list.SelectedItem).Open()))
                        body.Text = reader.ReadToEnd();
                    body.Select(0, 0);
                    body.ScrollToCaret();
                };
                list.SelectedItem = first;
                dialog.ActiveControl = list;
                dialog.ShowDialog(this);
            }
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "Не удалось открыть лицензии", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void Browse()
    {
        using (var dialog = new FolderBrowserDialog())
        {
            dialog.Description = "Выберите папку с Vietnam War.exe";
            dialog.SelectedPath = folder.Text;
            dialog.ShowNewFolderButton = false;
            if (dialog.ShowDialog(this) == DialogResult.OK)
                folder.Text = dialog.SelectedPath;
        }
    }

    private async Task RunOperation(bool uninstall)
    {
        string path = folder.Text.Trim().Trim('"');
        if (busy)
            return;
        if (path.Length == 0)
        {
            Browse();
            path = folder.Text;
            if (path.Length == 0)
                return;
        }
        busy = true;
        buttons.Enabled = false;
        browse.Enabled = false;
        folder.ReadOnly = true;
        UseWaitCursor = true;
        status.Text = uninstall ? "Удаление…" : "Подготовка файлов русификатора…";
        bool elevated = false;
        try
        {
            status.Text = await Task.Run(() => uninstall ? Installation.Uninstall(path) : Installation.Install(path, false));
            if (status.Text.Contains("\n"))
            {
                MessageBox.Show(this, status.Text, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                status.Text = "Удаление не завершено. Сохранены изменённые файлы.";
            }
        }
        catch (UnauthorizedAccessException error)
        {
            status.Text = "Для записи в папку игры нужны права администратора.";
            if (mayElevate)
                elevated = RestartElevated(path, uninstall);
            else
                MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception error)
        {
            status.Text = uninstall ? "Не удалось завершить удаление." : "Не удалось применить русификатор.";
            MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            UseWaitCursor = false;
            folder.ReadOnly = false;
            browse.Enabled = true;
            buttons.Enabled = true;
            busy = false;
        }
        if (elevated)
            Close();
    }

    private bool RestartElevated(string path, bool uninstall)
    {
        string absolute = Path.GetFullPath(path);
        int trailingSlashes = absolute.Length - absolute.TrimEnd('\\').Length;
        var start = new ProcessStartInfo(Application.ExecutablePath,
            (uninstall ? "--gui-uninstall" : "--gui-install") + " \"" + absolute + new string('\\', trailingSlashes) + "\"")
        {
            UseShellExecute = true,
            Verb = "runas"
        };
        try
        {
            using (Process.Start(start)) { }
            return true;
        }
        catch (Win32Exception error)
        {
            status.Text = error.NativeErrorCode == 1223 ? "Запрос прав администратора отменён." : "Не удалось запросить права администратора.";
            return false;
        }
    }
}
