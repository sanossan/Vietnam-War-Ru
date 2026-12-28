using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

internal static class Installation
{
    public const string GameExe = "Vietnam War.exe";
    private const string Product = "VietnamWar.Ru";
    private const string LedgerName = Product + ".install.json";
    private const string LoaderConfigPath = "BepInEx/config/BepInEx.cfg";
    private const string UnityLibraries = "Vietnam War_BackUpThisFolder_ButDontShipItWithYourGame/Managed";
    private const string MetadataPath = "Vietnam War_Data/il2cpp_data/Metadata/global-metadata.dat";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private static readonly string[] LegacySubtitlePaths =
    {
        "BepInEx/plugins/VietnamWar.Ru/ru/subtitle-segments.tsv",
        "BepInEx/plugins/VietnamWar.Ru/ru/subtitles-briefings.tsv",
        "BepInEx/plugins/VietnamWar.Ru/ru/subtitles-cockpit.tsv",
        "BepInEx/plugins/VietnamWar.Ru/ru/subtitles-commands.tsv",
        "BepInEx/plugins/VietnamWar.Ru/ru/subtitles-davis.tsv",
        "BepInEx/plugins/VietnamWar.Ru/ru/subtitles-radio.tsv",
        "BepInEx/plugins/VietnamWar.Ru/ru/subtitles.tsv"
    };

    private class FileRecord
    {
        public string path { get; set; }
        public string sha256 { get; set; }
    }

    private class Ledger
    {
        public int format { get; set; }
        public string version { get; set; }
        public string product { get; set; }
        public FileRecord[] files { get; set; }
    }

    private class GameBuild
    {
        public int steamApp { get; set; }
        public string[] requiredFiles { get; set; }
    }

    private class InstallFile
    {
        public FileRecord Record;
        public string Target;
        public Func<Stream> OpenSource;
    }

    private class FileChange
    {
        public string Target;
        public InstallFile Replacement;
        public FileRecord Previous;
        public string Staged;
        public string Backup;
        public bool Installed;
    }

    public static int AppId { get { return ReadResource<GameBuild>("build.json").steamApp; } }

    public static string Install(string folder, bool checkOnly)
    {
        string game = ValidateGame(folder);
        using (checkOnly ? null : LockInstallation(game))
            return InstallCore(game, checkOnly);
    }

    private static string InstallCore(string game, bool checkOnly)
    {
        ValidateLayout(game);
        string ledgerPath = SafePath(game, LedgerName);
        var oldLedger = ReadLedger(ledgerPath);
        var previous = oldLedger == null
            ? new Dictionary<string, FileRecord>(StringComparer.OrdinalIgnoreCase)
            : oldLedger.files.ToDictionary(file => file.path, StringComparer.OrdinalIgnoreCase);
        foreach (string marker in new[] { "winhttp.dll", "version.dll", "doorstop_config.ini", "MelonLoader" })
        {
            if (!previous.ContainsKey(marker) && Exists(SafePath(game, marker)))
                throw new InvalidOperationException("В папке игры есть файлы другого загрузчика или мода (" + marker + ").");
        }

        using (var data = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
        using (var payload = new ZipArchive(data, ZipArchiveMode.Read))
        {
            var files = CollectFiles(game, payload, previous);
            var changes = PlanChanges(game, files, previous);
            if (!checkOnly)
                ApplyChanges(game, ledgerPath, oldLedger != null, files, changes);
        }
        if (checkOnly)
            return "Игра и файлы русификатора прошли проверку.";
        return oldLedger == null ? "Русификатор установлен. Можно запускать игру." :
            "Русификатор обновлён. Можно запускать игру.";
    }

    public static string Uninstall(string folder)
    {
        string game = ValidateGame(folder);
        using (LockInstallation(game))
            return UninstallCore(game);
    }

    private static FileStream LockInstallation(string game)
    {
        return new FileStream(SafePath(game, Product + ".lock"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose);
    }

    private static string UninstallCore(string game)
    {
        string ledgerPath = SafePath(game, LedgerName);
        var ledger = ReadLedger(ledgerPath);
        if (ledger == null)
            return "Русификатор не зарегистрирован в выбранной папке.";

        var preserved = new List<string>();
        bool keptLoaderConfig = false;
        var targets = ledger.files.Select(file => SafePath(game, file.path)).ToArray();
        for (int i = 0; i < targets.Length; i++)
        {
            if (Matches(targets[i], ledger.files[i].sha256))
                File.Delete(targets[i]);
            else if (IsLoaderConfig(ledger.files[i].path, targets[i]))
                keptLoaderConfig = true;
            else if (Exists(targets[i]))
                preserved.Add(ledger.files[i].path);
        }
        if (preserved.Count != 0)
            return "Переместите перечисленные изменённые файлы и снова нажмите «Удалить».\n" + string.Join("\n", preserved);

        File.Delete(ledgerPath);
        return keptLoaderConfig ? "Русификатор удалён. Настройки BepInEx сохранены." : "Русификатор удалён.";
    }

    private static Ledger ReadLedger(string ledgerPath)
    {
        if (!Exists(ledgerPath))
            return null;
        var ledger = Json.Deserialize<Ledger>(File.ReadAllText(ledgerPath, Encoding.UTF8));
        if (ledger == null || ledger.format != 1 || ledger.product != Product || ledger.files == null)
            throw new InvalidDataException("Манифест установки повреждён.");

        var allowed = new HashSet<string>(ReadResource<Ledger>("payload.json").files.Select(file => file.path),
            StringComparer.OrdinalIgnoreCase);
        allowed.UnionWith(LegacySubtitlePaths);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in ledger.files)
        {
            if (file == null || string.IsNullOrEmpty(file.path) || string.IsNullOrEmpty(file.sha256) ||
                file.sha256.Length != 64 || !file.sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("Манифест установки повреждён.");
            file.path = file.path.Replace('\\', '/');
            const string prefix = "BepInEx/unity-libs/UnityEngine";
            bool unityLibrary = file.path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                file.path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && file.path.IndexOf('/', prefix.Length) < 0;
            if ((!allowed.Contains(file.path) && !unityLibrary) || !paths.Add(file.path))
                throw new InvalidDataException("Неверный файл в манифесте установки (" + file.path + ").");
        }
        return ledger;
    }

    private static List<InstallFile> CollectFiles(string game, ZipArchive payload, Dictionary<string, FileRecord> previous)
    {
        var files = new List<InstallFile>();
        foreach (var record in ReadResource<Ledger>("payload.json").files)
        {
            var entry = payload.GetEntry(record.path);
            if (entry == null || !HashMatches(entry.Open, record.sha256))
                throw new InvalidDataException("Повреждён файл установщика (" + record.path + ").");
            string target = SafePath(game, record.path);
            // A matching Doorstop version marker can remain after a previous loader was removed.
            if (record.path == ".doorstop_version" && !previous.ContainsKey(record.path) && Matches(target, record.sha256))
                continue;
            if (IsLoaderConfig(record.path, target))
            {
                FileRecord config;
                if (previous.TryGetValue(record.path, out config))
                    files.Add(new InstallFile { Record = config, Target = target });
                continue;
            }
            files.Add(new InstallFile { Record = record, Target = target, OpenSource = entry.Open });
        }

        string libraryDirectory = SafePath(game, UnityLibraries);
        if (!Directory.Exists(libraryDirectory))
            throw new InvalidOperationException("В папке игры отсутствуют библиотеки Unity. Проверьте целостность файлов в Steam.");
        var libraries = Directory.GetFiles(libraryDirectory, "UnityEngine*.dll");
        if (libraries.Length == 0)
            throw new InvalidOperationException("Библиотеки Unity не найдены. Проверьте целостность файлов в Steam.");
        foreach (string library in libraries)
        {
            string name = Path.GetFileName(library);
            string source = SafePath(game, UnityLibraries + "/" + name);
            string relative = "BepInEx/unity-libs/" + name;
            Func<Stream> open = () => File.OpenRead(source);
            files.Add(new InstallFile
            {
                Record = new FileRecord { path = relative, sha256 = Hash(open) },
                Target = SafePath(game, relative),
                OpenSource = open
            });
        }

        return files;
    }

    private static List<FileChange> PlanChanges(string game, List<InstallFile> files, Dictionary<string, FileRecord> previous)
    {
        var desired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changes = new List<FileChange>();
        foreach (var file in files)
        {
            string path = file.Record.path;
            if (!desired.Add(path))
                throw new InvalidDataException("Повторяющийся файл в установщике (" + path + ").");
            if (file.OpenSource == null)
                continue;
            FileRecord old;
            previous.TryGetValue(path, out old);
            if (Exists(file.Target))
            {
                RequireOwnedFile(file.Target, path, old);
                if (string.Equals(old.sha256, file.Record.sha256, StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            changes.Add(new FileChange { Target = file.Target, Replacement = file, Previous = old });
        }
        foreach (var old in previous.Values)
        {
            if (desired.Contains(old.path))
                continue;
            string target = SafePath(game, old.path);
            if (Exists(target))
            {
                RequireOwnedFile(target, old.path, old);
                changes.Add(new FileChange { Target = target, Previous = old });
            }
        }
        return changes;
    }

    private static void RequireOwnedFile(string target, string path, FileRecord previous)
    {
        if (previous == null)
            throw new InvalidOperationException("В папке игры уже есть посторонний файл или папка (" + path + ").");
        if (!Matches(target, previous.sha256))
            throw new InvalidOperationException("Файл русификатора изменён (" + path +
                "). Переместите его в отдельную папку и повторите обновление.");
    }

    private static void ApplyChanges(string game, string ledgerPath, bool updating, List<InstallFile> files, List<FileChange> changes)
    {
        var ledger = new Ledger { format = 1, version = ReleaseVersion.Current, product = Product, files = files.Select(file => file.Record).ToArray() };
        string stage = SafePath(game, Product + ".setup-" + Guid.NewGuid().ToString("N"));
        string stagedLedger = Path.Combine(stage, LedgerName);
        Directory.CreateDirectory(stage);
        bool keepBackup = false;
        try
        {
            // Verify the whole payload before touching the installed files.
            File.WriteAllText(stagedLedger, Json.Serialize(ledger), Encoding.UTF8);
            for (int i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                var file = change.Replacement;
                if (file == null)
                    continue;
                change.Staged = Path.Combine(stage, i + ".new");
                using (var source = file.OpenSource())
                using (var destination = new FileStream(change.Staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    source.CopyTo(destination);
                if (!Matches(change.Staged, file.Record.sha256))
                    throw new IOException("Контрольная сумма после записи не совпала для файла " + file.Record.path + ".");
            }

            // Staging a large update can take long enough for the game to reopen.
            ValidateGame(game);
            for (int i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                string path = change.Replacement == null ? change.Previous.path : change.Replacement.Record.path;
                string target = SafePath(game, path);
                if (Exists(target))
                {
                    RequireOwnedFile(target, path, change.Previous);
                    string backup = Path.Combine(stage, i + ".old");
                    File.Move(target, backup);
                    change.Backup = backup;
                }
                if (change.Staged != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Move(change.Staged, target);
                    change.Installed = true;
                }
            }
            if (updating)
                File.Replace(stagedLedger, ledgerPath, null);
            else
                File.Move(stagedLedger, ledgerPath);
        }
        catch
        {
            try
            {
                for (int i = changes.Count - 1; i >= 0; i--)
                {
                    var change = changes[i];
                    if (change.Installed)
                        File.Delete(change.Target);
                    if (change.Backup != null)
                        File.Move(change.Backup, change.Target);
                }
            }
            catch (Exception error)
            {
                keepBackup = true;
                throw new IOException("Не удалось восстановить все файлы. Резервные копии сохранены в папке " + stage + ".", error);
            }
            throw;
        }
        finally
        {
            if (!keepBackup)
            {
                try { Directory.Delete(stage, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static string ValidateGame(string folder)
    {
        string game = Path.GetFullPath(folder);
        string exe = SafePath(game, GameExe);
        if (!File.Exists(exe))
            throw new InvalidOperationException("Выберите папку, в которой находится " + GameExe + ".");
        foreach (var process in Process.GetProcessesByName("Vietnam War"))
        {
            using (process)
            {
                string running;
                try { running = process.MainModule.FileName; }
                catch (System.ComponentModel.Win32Exception) { running = exe; }
                catch (InvalidOperationException) { continue; }
                if (string.Equals(running, exe, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Закройте Vietnam War перед изменением русификатора.");
            }
        }
        return game;
    }

    private static void ValidateLayout(string game)
    {
        foreach (string file in ReadResource<GameBuild>("build.json").requiredFiles)
        {
            var info = new FileInfo(SafePath(game, file));
            if (!info.Exists || info.Length == 0)
                throw new InvalidOperationException("Отсутствует или пуст файл игры " + file +
                    ". Проверьте целостность файлов в Steam.");
        }

        using (var reader = new BinaryReader(File.OpenRead(SafePath(game, GameExe))))
        {
            // DOS header, PE header offset, signature and AMD64 machine type.
            var binary = reader.BaseStream;
            if (binary.Length < 64 || reader.ReadUInt16() != 0x5A4D)
                throw new InvalidOperationException("Для русификатора нужна Windows x64 версия Vietnam War.");
            binary.Position = 0x3C;
            uint peOffset = reader.ReadUInt32();
            if (peOffset > binary.Length - 6)
                throw new InvalidOperationException("Повреждён исполняемый файл игры " + GameExe + ".");
            binary.Position = peOffset;
            if (reader.ReadUInt32() != 0x00004550 || reader.ReadUInt16() != 0x8664)
                throw new InvalidOperationException("Для русификатора нужна Windows x64 версия Vietnam War.");
        }

        using (var reader = new BinaryReader(File.OpenRead(SafePath(game, MetadataPath))))
        {
            if (reader.BaseStream.Length < 8 || reader.ReadUInt32() != 0xFAB11BAF)
                throw new InvalidOperationException("Не распознаны метаданные Unity IL2CPP. Проверьте целостность файлов в Steam.");
        }
    }

    private static string SafePath(string root, string relative)
    {
        if (string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative) || relative.Contains(":"))
            throw new InvalidDataException("Неверный путь в манифесте.");
        string fullRoot = Path.GetFullPath(root).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        string target = Path.GetFullPath(Path.Combine(fullRoot, relative));
        if (!target.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) || target.Length == fullRoot.Length)
            throw new InvalidDataException("Путь выходит из папки установки.");
        string item = target;
        while (item.Length >= fullRoot.Length)
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(item); }
            catch (FileNotFoundException) { attributes = 0; }
            catch (DirectoryNotFoundException) { attributes = 0; }
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Выберите папку без символических ссылок внутри (" + item + ").");
            if (item != target && attributes != 0 && (attributes & FileAttributes.Directory) == 0)
                throw new IOException("Ожидалась папка, найден файл (" + item + ").");
            if (item.Length == fullRoot.Length)
                break;
            item = Path.GetDirectoryName(item);
        }
        return target;
    }

    private static bool Exists(string path)
    {
        return File.Exists(path) || Directory.Exists(path);
    }

    private static bool IsLoaderConfig(string relative, string target)
    {
        return string.Equals(relative.Replace('\\', '/'), LoaderConfigPath, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(target);
    }

    private static T ReadResource<T>(string name)
    {
        using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)))
            return Json.Deserialize<T>(reader.ReadToEnd());
    }

    private static bool Matches(string path, string expected)
    {
        return File.Exists(path) && HashMatches(() => File.OpenRead(path), expected);
    }

    private static bool HashMatches(Func<Stream> open, string expected)
    {
        return string.Equals(Hash(open), expected, StringComparison.OrdinalIgnoreCase);
    }

    private static string Hash(Func<Stream> open)
    {
        using (var stream = open())
        using (var sha256 = SHA256.Create())
            return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", "");
    }
}
