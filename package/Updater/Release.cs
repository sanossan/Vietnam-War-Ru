using System;
using System.IO;
using System.Collections.Generic;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal sealed class Release
{
    public const string Setup = "VietnamWar-ru-Setup.exe";
    const string Feed = "https://raw.githubusercontent.com/sanossan/Vietnam-War-Ru/updates/";
    const string Root = "https://github.com/sanossan/Vietnam-War-Ru/releases/";
    public int schema { get; set; }
    public int minimumClient { get; set; }
    public string tag { get; set; }
    public string name { get; set; }
    public string notes { get; set; }
    public Change[] history { get; set; }
    public sealed class Change
    {
        public string tag { get; set; }
        public string notes { get; set; }
    }

    // The menu already prints the newest version and download size.
    internal string EncodeChanges(string current, Func<int, string> readPage = null)
    {
        var installed = new Version(current);
        var previous = new Version(tag.Substring(1));
        var latest = previous;
        var entries = new SortedDictionary<Version, string>();
        entries[latest] = notes;
        foreach (var change in history ?? new Change[0])
        {
            if (change == null || !Regex.IsMatch(change.tag ?? "", @"\Av[0-9]+\.[0-9]+\.[0-9]+\z") ||
                String.IsNullOrWhiteSpace(change.notes) || change.notes.Length > 8000)
                throw new InvalidDataException("Некорректное описание выпуска.");
            var version = new Version(change.tag.Substring(1));
            if (version >= previous) throw new InvalidDataException("Неверный порядок выпусков.");
            previous = version;
            if (version > installed)
                entries[version] = change.notes;
        }
        if (readPage != null)
        {
            try
            {
                GitHubChanges.Merge(entries, installed, latest, readPage);
            }
            catch (Exception ex)
            {
                // Optional display data must never block a signed update.
                Updater.Log("GitHub Releases: " + ex.Message);
            }
        }
        var result = new StringBuilder(entries[latest]);
        var versions = new List<Version>(entries.Keys);
        versions.Reverse();
        foreach (var version in versions)
        {
            if (version != latest)
                result.Append("\n\nВерсия ").Append(version).Append("\n\n").Append(entries[version]);
        }
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(result.ToString()));
    }

    public string sha256 { get; set; }
    public long size { get; set; }

    internal static Release Parse(byte[] data, byte[] signature)
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("key.xml"))
        using (var reader = new StreamReader(stream))
        using (var key = new RSACryptoServiceProvider(new CspParameters(24)))
        {
            key.PersistKeyInCsp = false;
            key.FromXmlString(reader.ReadToEnd());
            if (!key.VerifyData(data, CryptoConfig.MapNameToOID("SHA256"), signature))
                throw new InvalidDataException("Неверная подпись обновления.");
        }
        var r = new JavaScriptSerializer().Deserialize<Release>(Encoding.UTF8.GetString(data));
        if (r.schema != 1 || r.minimumClient != 1 || r.name != Setup ||
            r.size <= 0 || r.size > 256L * 1024 * 1024 ||
            !Regex.IsMatch(r.tag, @"\Av[0-9]+\.[0-9]+\.[0-9]+\z") ||
            !Regex.IsMatch(r.sha256, @"\A[A-Fa-f0-9]{64}\z") ||
            String.IsNullOrWhiteSpace(r.notes) || r.notes.Length > 8000)
            throw new InvalidDataException("Неподдерживаемый формат обновления.");
        return r;
    }

    internal bool Newer(string current)
    {
        return new Version(tag.Substring(1)) > new Version(current);
    }

    internal static Release Latest()
    {
        if (Assembly.GetExecutingAssembly().GetManifestResourceInfo("key.xml") == null) return null;
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        return Parse(Metadata("update.json", 1048576), Metadata("update.sig", 1024));
    }

    static byte[] Metadata(string file, int maximum)
    {
        using (var output = new MemoryStream())
        {
            Transfer(Feed + file, output, maximum, delegate { });
            return output.ToArray();
        }
    }

    internal void Download(string path, Action<long> progress)
    {
        using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            Transfer(Root + "download/" + tag + "/" + Setup, output, size, progress);
    }

    internal static string ReadPage(int page)
    {
        const string api = "https://api.github.com/repos/sanossan/Vietnam-War-Ru/releases?per_page=100&page=";
        using (var output = new MemoryStream())
        {
            Transfer(api + page, output, 4194304, delegate { }, true);
            return Encoding.UTF8.GetString(output.ToArray());
        }
    }

    static void Transfer(string url, Stream output, long limit, Action<long> progress, bool api = false)
    {
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.UserAgent = "VietnamWar-Ru/" + ReleaseVersion.Current;
        request.Timeout = request.ReadWriteTimeout = api ? 5000 : 15000;
        request.MaximumAutomaticRedirections = 5;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using (var response = request.GetResponse())
        using (var input = response.GetResponseStream())
        {
            if (response.ResponseUri.Scheme != "https" || response.ContentLength > limit)
                throw new InvalidDataException("Недопустимый ответ сервера.");
            var buffer = new byte[65536];
            int count;
            while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + count > limit || clock.Elapsed.TotalSeconds > (api ? 8 : limit <= 1048576 ? 20 : 600))
                    throw new InvalidDataException("Превышен размер файла или время загрузки.");
                output.Write(buffer, 0, count);
                progress(output.Length);
            }
        }
    }

    internal void Verify(Stream input)
    {
        input.Position = 0;
        using (var hash = SHA256.Create())
            if (input.Length != size || !String.Equals(BitConverter.ToString(hash.ComputeHash(input)).Replace("-", ""),
                    sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Установщик повреждён.");
    }
}
