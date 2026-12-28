using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal static class GitHubChanges
{
    sealed class Item
    {
        public string tag_name { get; set; }
        public string body { get; set; }
        public bool draft { get; set; }
        public bool prerelease { get; set; }
    }

    internal static void Merge(IDictionary<Version, string> entries, Version installed,
        Version latest, Func<int, string> readPage)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = 4194304 };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int page = 1; ; page++)
        {
            if (clock.Elapsed.TotalSeconds > 10) throw new TimeoutException();
            var items = json.Deserialize<Item[]>(readPage(page));
            foreach (var item in items)
            {
                Version version;
                if (item.draft || item.prerelease ||
                    !Regex.IsMatch(item.tag_name ?? "", @"\Av[0-9]+\.[0-9]+\.[0-9]+\z") ||
                    !Version.TryParse(item.tag_name.Substring(1), out version) ||
                    version <= installed || version > latest) continue;

                var body = (item.body ?? "").Replace("\r", "");
                var heading = Regex.Match(body, @"(?im)^##[ \t]+Что нового[ \t]*$");
                if (!heading.Success) continue;
                var text = body.Substring(heading.Index + heading.Length);
                var end = Regex.Match(text, @"(?m)^#{1,2}[ \t]+");
                if (end.Success) text = text.Substring(0, end.Index);
                text = Regex.Replace(text.Trim(), @"(?m)^[-*+] +", "• ");
                text = text.Replace("`", "").Replace("**", "");
                if (text.Length > 0) entries[version] = text;
            }
            if (items.Length < 100) break;
        }
    }
}
