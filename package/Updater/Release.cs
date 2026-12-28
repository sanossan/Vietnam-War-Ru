using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal sealed class Release
{
    public const string Setup = "VietnamWar-ru-Setup.exe";
    const string Root = "https://github.com/sanossan/Vietnam-War-Ru/releases/";
    public int schema { get; set; }
    public int minimumClient { get; set; }
    public string tag { get; set; }
    public string name { get; set; }
    public string notes { get; set; }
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
        return Parse(Metadata("update.json", 65536), Metadata("update.sig", 1024));
    }

    static byte[] Metadata(string file, int maximum)
    {
        using (var output = new MemoryStream())
        {
            Transfer("latest/download/" + file, output, maximum, delegate { });
            return output.ToArray();
        }
    }

    internal void Download(string path, Action<long> progress)
    {
        using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            Transfer("download/" + tag + "/" + Setup, output, size, progress);
    }

    static void Transfer(string relative, Stream output, long limit, Action<long> progress)
    {
        var request = (HttpWebRequest)WebRequest.Create(Root + relative);
        request.UserAgent = "VietnamWar-Ru/" + ReleaseVersion.Current;
        request.Timeout = request.ReadWriteTimeout = 15000;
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
                if (output.Length + count > limit || clock.Elapsed.TotalSeconds > (limit <= 65536 ? 20 : 600))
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
